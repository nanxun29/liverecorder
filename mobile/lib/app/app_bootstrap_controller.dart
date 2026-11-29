import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:live_recorder_mobile/app/app_dependencies.dart';
import 'package:live_recorder_mobile/core/config/api_config.dart';
import 'package:live_recorder_mobile/core/persistence/app_config_storage.dart';
import 'package:live_recorder_mobile/core/utils/backend_base_url.dart';

typedef AppDependenciesFactory<T extends AppDependencyBundle> =
    T Function(String baseUrl);

abstract interface class BackendConfigHandle extends Listenable {
  String get seedBaseUrl;
  String? get backendBaseUrl;
  bool get hasConfiguredBackend;
  bool get isInitializing;
  String? get initializationErrorMessage;

  Future<void> initialize();
  Future<void> saveInitialBackendBaseUrl(String rawValue);
  Future<bool> updateBackendBaseUrl(String rawValue);
}

class AppBootstrapController<T extends AppDependencyBundle>
    extends ChangeNotifier
    implements BackendConfigHandle {
  AppBootstrapController({
    required ApiConfig config,
    required BackendConfigStore configStorage,
    required AppDependenciesFactory<T> dependenciesFactory,
    Duration restoreTimeout = const Duration(seconds: 15),
  }) : _config = config,
       _configStorage = configStorage,
       _dependenciesFactory = dependenciesFactory,
       _restoreTimeout = restoreTimeout;

  final ApiConfig _config;
  final BackendConfigStore _configStorage;
  final AppDependenciesFactory<T> _dependenciesFactory;

  /// Budget for the startup session restore. A hung backend must never pin the
  /// splash screen forever.
  final Duration _restoreTimeout;

  T? _dependencies;
  String? _backendBaseUrl;
  bool _isInitializing = true;
  String? _initializationErrorMessage;

  T? get dependencies => _dependencies;

  @override
  String get seedBaseUrl => _config.seedBaseUrl;

  @override
  String? get backendBaseUrl => _backendBaseUrl;

  @override
  bool get hasConfiguredBackend =>
      _backendBaseUrl != null && _backendBaseUrl!.isNotEmpty;

  @override
  bool get isInitializing => _isInitializing;

  @override
  String? get initializationErrorMessage => _initializationErrorMessage;

  @override
  Future<void> initialize() async {
    _setInitializing(true);
    try {
      final storedBaseUrl = await _configStorage.readBackendBaseUrl();
      if (storedBaseUrl == null || storedBaseUrl.trim().isEmpty) {
        _disposeDependencies();
        _backendBaseUrl = null;
        return;
      }

      final normalizedBaseUrl = normalizeBackendBaseUrl(storedBaseUrl);
      _backendBaseUrl = normalizedBaseUrl;
      await _rebuildDependencies(normalizedBaseUrl);
    } on FormatException {
      await _configStorage.clear();
      _disposeDependencies();
      _backendBaseUrl = null;
    } on TimeoutException {
      _disposeDependencies();
      _backendBaseUrl = null;
      _initializationErrorMessage = '启动恢复超时，请检查后端连接后重试';
    } catch (_) {
      _disposeDependencies();
      _backendBaseUrl = null;
      _initializationErrorMessage = '读取后端地址失败，请重试';
    } finally {
      _setInitializing(false);
    }
  }

  @override
  Future<void> saveInitialBackendBaseUrl(String rawValue) async {
    final normalizedBaseUrl = normalizeBackendBaseUrl(rawValue);
    await _persistAndApplyBackendBaseUrl(
      normalizedBaseUrl,
      clearExistingSession: false,
    );
  }

  @override
  Future<bool> updateBackendBaseUrl(String rawValue) async {
    final normalizedBaseUrl = normalizeBackendBaseUrl(rawValue);
    if (normalizedBaseUrl == _backendBaseUrl) {
      return false;
    }

    await _persistAndApplyBackendBaseUrl(
      normalizedBaseUrl,
      clearExistingSession: true,
    );
    return true;
  }

  Future<void> _persistAndApplyBackendBaseUrl(
    String normalizedBaseUrl, {
    required bool clearExistingSession,
  }) async {
    final previousDependencies = _dependencies;
    _setInitializing(true);

    try {
      await _configStorage.writeBackendBaseUrl(normalizedBaseUrl);
      if (clearExistingSession) {
        await previousDependencies?.sessionController.clearLocalSession();
      }

      _backendBaseUrl = normalizedBaseUrl;
      await _rebuildDependencies(normalizedBaseUrl);
    } catch (error) {
      if (!identical(previousDependencies, _dependencies)) {
        _dependencies?.dispose();
        _dependencies = previousDependencies;
      }
      rethrow;
    } finally {
      _setInitializing(false);
    }
  }

  Future<void> _rebuildDependencies(String baseUrl) async {
    final nextDependencies = _dependenciesFactory(baseUrl);
    final previousDependencies = _dependencies;
    _dependencies = nextDependencies;

    try {
      await nextDependencies.sessionController.restore().timeout(
        _restoreTimeout,
      );
      previousDependencies?.dispose();
    } catch (_) {
      nextDependencies.dispose();
      _dependencies = previousDependencies;
      rethrow;
    }
  }

  void _setInitializing(bool value) {
    _isInitializing = value;
    if (value) {
      _initializationErrorMessage = null;
    }
    notifyListeners();
  }

  void _disposeDependencies() {
    final dependencies = _dependencies;
    _dependencies = null;
    dependencies?.dispose();
  }

  @override
  void dispose() {
    _disposeDependencies();
    super.dispose();
  }
}
