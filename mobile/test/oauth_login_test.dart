import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/persistence/session_storage.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/auth_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/oauth_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/app_session_controller.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/login_page.dart';

void main() {
  group('AppSessionController.loginWithOAuth', () {
    test(
      'a provider fetch failure leaves local password login usable',
      () async {
        final repository = _FakeOAuthRepository()
          ..providerError = const ApiException(
            message: '后端服务暂时不可用',
            statusCode: 503,
            kind: ApiExceptionKind.http,
          );
        final storage = _FakeSessionStorage();
        final controller = AppSessionController(
          authRepository: _FakeAuthRepository(),
          sessionStorage: storage,
          oauthRepository: repository,
        );

        expect(await controller.loadOAuthProvider(), isNull);
        expect(controller.oauthProvider, isNull);

        await controller.login(username: 'alice', password: 'secret');

        expect(controller.isLoggedIn, isTrue);
        expect(controller.token, 'local-token');
        expect(storage.payload?['token'], 'local-token');
        expect(repository.pollCount, 0);
        controller.dispose();
      },
    );

    test(
      'a successful device poll stores the session like a password login',
      () async {
        final repository = _FakeOAuthRepository()
          ..pollResults.addAll(<OAuthDevicePollResult>[
            const OAuthDevicePollResult(status: 'pending', message: '等待授权'),
            OAuthDevicePollResult(
              status: 'succeeded',
              session: _sessionPayload(),
            ),
          ]);
        final storage = _FakeSessionStorage();
        final List<Uri> launched = <Uri>[];
        final controller = AppSessionController(
          authRepository: _FakeAuthRepository(),
          sessionStorage: storage,
          oauthRepository: repository,
          externalLauncher: (Uri uri) async {
            launched.add(uri);
            return true;
          },
        );

        OAuthDeviceAuthorization? announced;
        final LoginResponse session = await controller.loginWithOAuth(
          onAuthorization: (OAuthDeviceAuthorization value) =>
              announced = value,
        );

        expect(announced?.userCode, 'ABCD-1234');
        expect(
          launched.single.toString(),
          'https://example.com/auth/device?code=ABCD-1234',
        );
        expect(repository.pollCount, 2);
        expect(session.token, 'sso-token');
        expect(controller.isLoggedIn, isTrue);
        expect(controller.token, 'sso-token');
        expect(controller.user?.username, 'alice');
        expect(storage.writeCount, 1);
        expect(storage.payload?['token'], 'sso-token');
        expect(storage.payload?['expiresAt'], '2026-12-31T01:00:00Z');
        expect(controller.pendingDeviceAuthorization, isNull);
        controller.dispose();
      },
    );

    test('slowDown backs off before polling again', () async {
      final repository = _FakeOAuthRepository()
        ..pollResults.addAll(<OAuthDevicePollResult>[
          const OAuthDevicePollResult(status: 'slowDown'),
          OAuthDevicePollResult(
            status: 'succeeded',
            session: _sessionPayload(),
          ),
        ]);
      final controller = AppSessionController(
        authRepository: _FakeAuthRepository(),
        sessionStorage: _FakeSessionStorage(),
        oauthRepository: repository,
        externalLauncher: (Uri uri) async => true,
      );

      final Stopwatch stopwatch = Stopwatch()..start();
      final LoginResponse session = await controller.loginWithOAuth();
      stopwatch.stop();

      expect(session.token, 'sso-token');
      expect(repository.pollCount, 2);
      // intervalSeconds is 1s; slowDown must double it to 2s.
      expect(stopwatch.elapsedMilliseconds, greaterThanOrEqualTo(1900));
      controller.dispose();
    });

    test('cancelling during polling aborts and stores nothing', () async {
      final repository = _FakeOAuthRepository()..blockPolling = true;
      final storage = _FakeSessionStorage();
      final controller = AppSessionController(
        authRepository: _FakeAuthRepository(),
        sessionStorage: storage,
        oauthRepository: repository,
        externalLauncher: (Uri uri) async => true,
      );

      final CancelToken token = CancelToken();
      final Future<LoginResponse> pending = controller.loginWithOAuth(
        cancelToken: token,
      );

      await Future<void>.delayed(const Duration(milliseconds: 20));
      expect(repository.pollCount, greaterThan(0));

      final Future<void> expectation = expectLater(
        pending,
        throwsA(isA<ApiCancelledException>()),
      );
      token.cancel();
      await expectation;

      expect(storage.writeCount, 0);
      expect(controller.isLoggedIn, isFalse);
      expect(controller.token, isNull);
      controller.dispose();
    });

    test('disposing the controller aborts an in-flight device login', () async {
      final repository = _FakeOAuthRepository()..blockPolling = true;
      final storage = _FakeSessionStorage();
      final controller = AppSessionController(
        authRepository: _FakeAuthRepository(),
        sessionStorage: storage,
        oauthRepository: repository,
        externalLauncher: (Uri uri) async => true,
      );

      final Future<LoginResponse> pending = controller.loginWithOAuth();
      await Future<void>.delayed(const Duration(milliseconds: 20));
      expect(repository.pollCount, greaterThan(0));

      final Future<void> expectation = expectLater(
        pending,
        throwsA(isA<ApiCancelledException>()),
      );
      controller.dispose();
      await expectation;

      expect(storage.writeCount, 0);
    });

    test(
      'a denied authorization surfaces the backend message and stores nothing',
      () async {
        final repository = _FakeOAuthRepository()
          ..pollResults.add(
            const OAuthDevicePollResult(
              status: 'denied',
              message: 'SSO 分组校验未通过：您不在允许的用户组内',
            ),
          );
        final storage = _FakeSessionStorage();
        final controller = AppSessionController(
          authRepository: _FakeAuthRepository(),
          sessionStorage: storage,
          oauthRepository: repository,
          externalLauncher: (Uri uri) async => true,
        );

        await expectLater(
          controller.loginWithOAuth(),
          throwsA(
            isA<ApiException>().having(
              (ApiException error) => error.message,
              'message',
              'SSO 分组校验未通过：您不在允许的用户组内',
            ),
          ),
        );

        expect(controller.isLoggedIn, isFalse);
        expect(storage.writeCount, 0);
        controller.dispose();
      },
    );

    test(
      'an expired device code surfaces a readable message and stores nothing',
      () async {
        final repository = _FakeOAuthRepository()
          ..pollResults.add(const OAuthDevicePollResult(status: 'expired'));
        final storage = _FakeSessionStorage();
        final controller = AppSessionController(
          authRepository: _FakeAuthRepository(),
          sessionStorage: storage,
          oauthRepository: repository,
          externalLauncher: (Uri uri) async => true,
        );

        await expectLater(
          controller.loginWithOAuth(),
          throwsA(
            isA<ApiException>().having(
              (ApiException error) => error.message,
              'message',
              '设备码已过期，请重新发起单点登录',
            ),
          ),
        );

        expect(controller.isLoggedIn, isFalse);
        expect(storage.writeCount, 0);
        controller.dispose();
      },
    );

    test(
      'a missing session payload is reported instead of storing junk',
      () async {
        final repository = _FakeOAuthRepository()
          ..pollResults.add(const OAuthDevicePollResult(status: 'succeeded'));
        final storage = _FakeSessionStorage();
        final controller = AppSessionController(
          authRepository: _FakeAuthRepository(),
          sessionStorage: storage,
          oauthRepository: repository,
          externalLauncher: (Uri uri) async => true,
        );

        await expectLater(
          controller.loginWithOAuth(),
          throwsA(isA<ApiException>()),
        );

        expect(controller.isLoggedIn, isFalse);
        expect(storage.writeCount, 0);
        controller.dispose();
      },
    );

    test(
      'without an OAuth repository the device flow reports unavailability',
      () async {
        final controller = AppSessionController(
          authRepository: _FakeAuthRepository(),
          sessionStorage: _FakeSessionStorage(),
        );

        expect(controller.isOAuthAvailable, isFalse);
        expect(await controller.loadOAuthProvider(), isNull);
        await expectLater(
          controller.loginWithOAuth(),
          throwsA(isA<ApiException>()),
        );
        controller.dispose();
      },
    );
  });

  group('LoginPage', () {
    testWidgets(
      'shows the SSO button and hides the password form when disabled',
      (WidgetTester tester) async {
        final controller = _buildController(
          provider: const OAuthProviderInfo(
            enabled: true,
            displayName: 'Keycloak',
            misconfigured: false,
            misconfiguredReason: null,
            allowLocalPasswordLogin: false,
            deviceFlowEnabled: true,
          ),
        );

        await tester.pumpWidget(_wrap(controller));
        await tester.pumpAndSettle();

        expect(find.text('使用 Keycloak 登录'), findsOneWidget);
        expect(find.text('用户名'), findsNothing);
        expect(find.text('密码'), findsNothing);
        expect(find.text('该后端已关闭本地账号密码登录，请使用单点登录。'), findsOneWidget);
      },
    );

    testWidgets('keeps the password form usable when discovery fails', (
      WidgetTester tester,
    ) async {
      final controller = _buildController(providerError: true);

      await tester.pumpWidget(_wrap(controller));
      await tester.pumpAndSettle();

      expect(find.text('用户名'), findsOneWidget);
      expect(find.text('密码'), findsOneWidget);
      expect(find.widgetWithText(FilledButton, '登录'), findsOneWidget);
      expect(find.textContaining('使用 '), findsNothing);
    });

    testWidgets('warns when the provider is enabled but misconfigured', (
      WidgetTester tester,
    ) async {
      final controller = _buildController(
        provider: const OAuthProviderInfo(
          enabled: true,
          displayName: '企业 SSO',
          misconfigured: true,
          misconfiguredReason: '尚未配置允许的用户组',
          allowLocalPasswordLogin: true,
          deviceFlowEnabled: true,
        ),
      );

      await tester.pumpWidget(_wrap(controller));
      await tester.pumpAndSettle();

      expect(find.text('单点登录配置不完整：尚未配置允许的用户组'), findsOneWidget);
      expect(find.text('使用 企业 SSO 登录'), findsOneWidget);
      expect(
        tester
            .widget<FilledButton>(
              find.widgetWithText(FilledButton, '使用 企业 SSO 登录'),
            )
            .onPressed,
        isNull,
      );
      // Local login stays available next to SSO.
      expect(find.text('用户名'), findsOneWidget);
    });
  });
}

Widget _wrap(AppSessionController controller) {
  addTearDown(controller.dispose);
  return MaterialApp(home: LoginPage(sessionController: controller));
}

AppSessionController _buildController({
  OAuthProviderInfo? provider,
  bool providerError = false,
}) {
  final repository = _FakeOAuthRepository();
  if (providerError) {
    repository.providerError = const ApiException(
      message: '后端不可用',
      kind: ApiExceptionKind.network,
    );
  } else {
    repository.provider = provider;
  }

  return AppSessionController(
    authRepository: _FakeAuthRepository(),
    sessionStorage: _FakeSessionStorage(),
    oauthRepository: repository,
    externalLauncher: (Uri uri) async => true,
  );
}

Map<String, dynamic> _sessionPayload() {
  return <String, dynamic>{
    'token': 'sso-token',
    'expiresAt': '2026-12-31T01:00:00Z',
    'user': <String, dynamic>{
      'userId': 'u-1',
      'username': 'alice',
      'displayName': 'Alice',
    },
  };
}

ApiClient _unusedApiClient() {
  return ApiClient(
    baseUrl: 'https://example.com',
    tokenProvider: () => null,
    onUnauthorized: () async {},
  );
}

class _FakeAuthRepository extends AuthRepository {
  _FakeAuthRepository() : super(_unusedApiClient());

  @override
  Future<LoginResponse> login({
    required String username,
    required String password,
    ApiRequestOptions? options,
  }) async {
    return LoginResponse.fromJson(<String, dynamic>{
      'token': 'local-token',
      'expiresAt': '2026-12-31T01:00:00Z',
      'user': <String, dynamic>{
        'userId': 'local-1',
        'username': username,
        'displayName': username,
      },
    });
  }
}

class _FakeSessionStorage extends SessionStorage {
  Map<String, dynamic>? payload;
  int writeCount = 0;
  int clearCount = 0;

  @override
  Future<Map<String, dynamic>?> read() async => payload;

  @override
  Future<void> write(Map<String, dynamic> payload) async {
    writeCount += 1;
    this.payload = Map<String, dynamic>.from(payload);
  }

  @override
  Future<void> clear() async {
    clearCount += 1;
    payload = null;
  }
}

class _FakeOAuthRepository extends OAuthRepository {
  _FakeOAuthRepository() : super(apiClient: _unusedApiClient());

  OAuthProviderInfo? provider;
  Object? providerError;
  Object? startError;
  bool blockPolling = false;
  int pollCount = 0;
  final List<OAuthDevicePollResult> pollResults = <OAuthDevicePollResult>[];

  @override
  Future<OAuthProviderInfo?> getProvider({ApiRequestOptions? options}) async {
    final Object? failure = providerError;
    if (failure != null) {
      throw failure;
    }
    return provider;
  }

  @override
  Future<OAuthDeviceAuthorization> startDeviceAuthorization({
    ApiRequestOptions? options,
  }) async {
    final Object? failure = startError;
    if (failure != null) {
      throw failure;
    }
    return OAuthDeviceAuthorization(
      userCode: 'ABCD-1234',
      verificationUri: 'https://example.com/auth/device?code=ABCD-1234',
      intervalSeconds: 1,
      expiresAt: DateTime.now().add(const Duration(minutes: 5)),
      providerDriven: false,
    );
  }

  @override
  Future<OAuthDevicePollResult> pollDeviceAuthorization(
    String userCode, {
    ApiRequestOptions? options,
  }) async {
    pollCount += 1;

    if (blockPolling) {
      // Mirrors the real client: the request only ends when it is cancelled.
      final CancelToken? token = options?.cancelToken;
      await Future.any<void>(<Future<void>>[
        Completer<void>().future,
        token!.whenCancelled,
      ]);
      token.throwIfCancelled();
    }

    if (pollResults.isEmpty) {
      return const OAuthDevicePollResult(status: 'pending');
    }
    final int index = pollCount - 1 < pollResults.length
        ? pollCount - 1
        : pollResults.length - 1;
    return pollResults[index];
  }
}
