import 'package:flutter/foundation.dart';
import 'package:live_recorder_mobile/core/persistence/session_storage.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/auth_repository.dart';

abstract interface class SessionControllerHandle extends Listenable {
  bool get isRestoring;
  bool get isLoggedIn;

  Future<void> restore();
  Future<void> clearLocalSession();
  void dispose();
}

class AppSessionController extends ChangeNotifier implements SessionControllerHandle {
  AppSessionController({
    required AuthRepository authRepository,
    required SessionStorage sessionStorage,
  })  : _authRepository = authRepository,
        _sessionStorage = sessionStorage;

  final AuthRepository _authRepository;
  final SessionStorage _sessionStorage;

  LoginResponse? _session;
  bool _isRestoring = true;

  @override
  bool get isRestoring => _isRestoring;
  @override
  bool get isLoggedIn => token != null && token!.isNotEmpty;
  String? get token => _session?.token;
  AuthenticatedUser? get user => _session?.user;
  LoginResponse? get session => _session;

  @override
  Future<void> restore() async {
    _isRestoring = true;
    notifyListeners();

    final persisted = await _sessionStorage.read();
    if (persisted != null) {
      _session = LoginResponse.fromJson(persisted);
    }

    _isRestoring = false;
    notifyListeners();
  }

  Future<void> login({
    required String username,
    required String password,
  }) async {
    final session = await _authRepository.login(
      username: username,
      password: password,
    );
    _session = session;
    await _sessionStorage.write(session.toJson());
    notifyListeners();
  }

  Future<void> logout() async {
    try {
      await _authRepository.logout();
    } finally {
      await clearLocalSession();
    }
  }

  Future<void> changePassword({
    required String currentPassword,
    required String newPassword,
  }) {
    return _authRepository.changePassword(
      currentPassword: currentPassword,
      newPassword: newPassword,
    );
  }

  Future<void> handleUnauthorized() async {
    await clearLocalSession();
  }

  @override
  Future<void> clearLocalSession() async {
    _session = null;
    await _sessionStorage.clear();
    notifyListeners();
  }
}
