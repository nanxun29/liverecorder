import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/persistence/session_storage.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/auth_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/oauth_repository.dart';
import 'package:url_launcher/url_launcher.dart';

/// Opens an external url. Injectable so the SSO flow stays unit testable.
typedef OAuthExternalLauncher = Future<bool> Function(Uri uri);

abstract interface class SessionControllerHandle extends Listenable {
  bool get isRestoring;
  bool get isLoggedIn;

  Future<void> restore();
  Future<void> clearLocalSession();
  void dispose();
}

class AppSessionController extends ChangeNotifier
    implements SessionControllerHandle {
  AppSessionController({
    required AuthRepository authRepository,
    required SessionStorage sessionStorage,
    OAuthRepository? oauthRepository,
    OAuthExternalLauncher? externalLauncher,
  }) : _authRepository = authRepository,
       _sessionStorage = sessionStorage,
       _oauthRepository = oauthRepository,
       _externalLauncher = externalLauncher ?? _launchExternally;

  final AuthRepository _authRepository;
  final SessionStorage _sessionStorage;
  final OAuthRepository? _oauthRepository;
  final OAuthExternalLauncher _externalLauncher;
  final CancelToken _lifecycleToken = CancelToken();

  LoginResponse? _session;
  bool _isRestoring = true;
  bool _disposed = false;
  OAuthProviderInfo? _oauthProvider;
  OAuthDeviceAuthorization? _pendingDeviceAuthorization;

  @override
  bool get isRestoring => _isRestoring;
  @override
  bool get isLoggedIn => token != null && token!.isNotEmpty;
  String? get token => _session?.token;
  AuthenticatedUser? get user => _session?.user;
  LoginResponse? get session => _session;

  /// Last provider information returned by `GET /api/auth/oauth/provider`.
  OAuthProviderInfo? get oauthProvider => _oauthProvider;

  /// Device code currently being polled while the user authorizes in a browser.
  OAuthDeviceAuthorization? get pendingDeviceAuthorization =>
      _pendingDeviceAuthorization;

  bool get isOAuthAvailable => _oauthRepository != null;

  @override
  Future<void> restore() async {
    _isRestoring = true;
    _notify();

    final persisted = await _sessionStorage.read();
    if (persisted != null) {
      _session = LoginResponse.fromJson(persisted);
    }

    _isRestoring = false;
    _notify();
  }

  Future<void> login({
    required String username,
    required String password,
    CancelToken? cancelToken,
  }) async {
    final session = await _authRepository.login(
      username: username,
      password: password,
      options: ApiRequestOptions(cancelToken: cancelToken),
    );
    await _storeSession(session);
  }

  /// Loads the SSO provider info. Returns `null` when SSO is unavailable or the
  /// discovery call failed, so the password form always stays usable.
  Future<OAuthProviderInfo?> loadOAuthProvider({
    CancelToken? cancelToken,
  }) async {
    final OAuthRepository? repository = _oauthRepository;
    if (repository == null) {
      return null;
    }

    OAuthProviderInfo? provider;
    try {
      provider = await repository.getProvider(
        options: ApiRequestOptions(cancelToken: cancelToken),
      );
    } catch (_) {
      // SSO discovery is optional: any failure keeps local login available.
      provider = null;
    }

    _oauthProvider = provider;
    _notify();
    return provider;
  }

  /// Runs the RFC 8628 device-code login: start, open the verification page,
  /// then poll until the backend resolves the authorization.
  ///
  /// Throws [ApiCancelledException] when [cancelToken] is cancelled (or the
  /// controller is disposed) and [ApiException] for denied/expired/failed
  /// authorizations. A successful authorization is stored exactly like a
  /// password login.
  Future<LoginResponse> loginWithOAuth({
    CancelToken? cancelToken,
    void Function(OAuthDeviceAuthorization authorization)? onAuthorization,
    void Function(OAuthDevicePollResult result)? onPoll,
  }) async {
    final OAuthRepository? repository = _oauthRepository;
    if (repository == null) {
      throw const ApiException(message: '当前后端未启用单点登录');
    }
    if (_disposed) {
      throw const ApiCancelledException();
    }
    cancelToken?.throwIfCancelled();

    final CancelToken token = CancelToken();
    // The inner token dies with either the caller token or the controller.
    _mirrorCancellation(target: token, source: _lifecycleToken);
    _mirrorCancellation(target: token, source: cancelToken);
    token.throwIfCancelled();

    final OAuthDeviceAuthorization authorization = await repository
        .startDeviceAuthorization(
          options: ApiRequestOptions(cancelToken: token),
        );
    token.throwIfCancelled();

    if (authorization.userCode.trim().isEmpty) {
      throw const ApiException(message: '设备码登录未返回用户码，请稍后重试');
    }

    _pendingDeviceAuthorization = authorization;
    _notify();
    onAuthorization?.call(authorization);

    await _openVerificationUri(authorization.verificationUri);

    try {
      return await _pollUntilResolved(
        repository: repository,
        authorization: authorization,
        token: token,
        onPoll: onPoll,
      );
    } finally {
      _pendingDeviceAuthorization = null;
      _notify();
    }
  }

  Future<void> logout({CancelToken? cancelToken}) async {
    try {
      await _authRepository.logout(
        options: ApiRequestOptions(cancelToken: cancelToken),
      );
    } finally {
      await clearLocalSession();
    }
  }

  Future<void> changePassword({
    required String currentPassword,
    required String newPassword,
    CancelToken? cancelToken,
  }) {
    return _authRepository.changePassword(
      currentPassword: currentPassword,
      newPassword: newPassword,
      options: ApiRequestOptions(cancelToken: cancelToken),
    );
  }

  Future<void> handleUnauthorized() async {
    await clearLocalSession();
  }

  @override
  Future<void> clearLocalSession() async {
    _session = null;
    await _sessionStorage.clear();
    _notify();
  }

  Future<LoginResponse> _pollUntilResolved({
    required OAuthRepository repository,
    required OAuthDeviceAuthorization authorization,
    required CancelToken token,
    void Function(OAuthDevicePollResult result)? onPoll,
  }) async {
    final int seconds = authorization.intervalSeconds > 0
        ? authorization.intervalSeconds
        : 5;
    Duration interval = Duration(seconds: seconds);
    final DateTime? expiresAt = authorization.expiresAt?.toLocal();
    var firstPoll = true;

    while (true) {
      token.throwIfCancelled();

      if (expiresAt != null && !DateTime.now().isBefore(expiresAt)) {
        throw const ApiException(message: '设备码已过期，请重新发起单点登录');
      }

      if (!firstPoll) {
        await _delayOrCancel(interval, token);
      }
      firstPoll = false;

      final OAuthDevicePollResult result = await repository
          .pollDeviceAuthorization(
            authorization.userCode,
            options: ApiRequestOptions(cancelToken: token),
          );
      token.throwIfCancelled();
      onPoll?.call(result);

      if (result.isSucceeded) {
        final Map<String, dynamic>? payload = OAuthRepository.decodeSession(
          result,
        );
        if (payload == null) {
          throw const ApiException(message: '单点登录成功但未返回会话信息');
        }

        final LoginResponse session = LoginResponse.fromJson(payload);
        if (session.token.trim().isEmpty) {
          throw const ApiException(message: '单点登录返回的会话无效');
        }

        await _storeSession(session);
        return session;
      }

      if (result.isFailed) {
        throw ApiException(message: _failureMessage(result));
      }

      if (result.status == 'slowDown') {
        final Duration backedOff = interval * 2;
        interval = backedOff > const Duration(seconds: 60)
            ? const Duration(seconds: 60)
            : backedOff;
      }
    }
  }

  Future<void> _storeSession(LoginResponse session) async {
    _session = session;
    await _sessionStorage.write(session.toJson());
    _notify();
  }

  Future<void> _openVerificationUri(String uri) async {
    final String trimmed = uri.trim();
    if (trimmed.isEmpty) {
      return;
    }

    final Uri? parsed = Uri.tryParse(trimmed);
    if (parsed == null || !parsed.hasScheme) {
      return;
    }

    try {
      await _externalLauncher(parsed);
    } catch (_) {
      // Opening the browser must never abort the device flow: the user code and
      // the verification address stay visible on the login page.
    }
  }

  /// Cancellable delay. Cancelling [token] disposes the timer instead of leaving
  /// it pending, which keeps widget tests free of stray timers.
  Future<void> _delayOrCancel(Duration duration, CancelToken token) {
    token.throwIfCancelled();

    final Completer<void> completer = Completer<void>();
    final Timer timer = Timer(duration, () {
      if (!completer.isCompleted) {
        completer.complete();
      }
    });

    unawaited(
      token.whenCancelled.then<void>((void _) {
        timer.cancel();
        if (!completer.isCompleted) {
          completer.completeError(const ApiCancelledException());
        }
      }),
    );

    return completer.future;
  }

  void _mirrorCancellation({
    required CancelToken target,
    required CancelToken? source,
  }) {
    if (source == null) {
      return;
    }
    unawaited(source.whenCancelled.then<void>((void _) => target.cancel()));
  }

  String _failureMessage(OAuthDevicePollResult result) {
    final String message = (result.message ?? '').trim();
    if (message.isNotEmpty) {
      return message;
    }

    switch (result.status) {
      case 'denied':
        return '单点登录被拒绝，请联系管理员确认账号权限';
      case 'expired':
        return '设备码已过期，请重新发起单点登录';
      default:
        return '单点登录失败，请稍后重试';
    }
  }

  void _notify() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _lifecycleToken.cancel();
    super.dispose();
  }

  static Future<bool> _launchExternally(Uri uri) {
    return launchUrl(uri, mode: LaunchMode.externalApplication);
  }
}
