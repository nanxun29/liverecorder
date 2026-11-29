import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:live_recorder_mobile/app/app_bootstrap_controller.dart';
import 'package:live_recorder_mobile/app/app_dependencies.dart';
import 'package:live_recorder_mobile/core/config/api_config.dart';
import 'package:live_recorder_mobile/core/persistence/app_config_storage.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/app_session_controller.dart';

void main() {
  group('AppBootstrapController', () {
    test('stays unconfigured when no backend address is stored', () async {
      final controller = AppBootstrapController<_FakeDependencyBundle>(
        config: const ApiConfig(seedBaseUrl: 'https://seed.example.com'),
        configStorage: _FakeBackendConfigStore(),
        dependenciesFactory: _FakeDependencyBundle.new,
      );

      await controller.initialize();

      expect(controller.hasConfiguredBackend, isFalse);
      expect(controller.backendBaseUrl, isNull);
      expect(controller.dependencies, isNull);
    });

    test('restores dependencies from stored backend address', () async {
      final store = _FakeBackendConfigStore(
        storedBaseUrl: 'https://example.com/live-recorder/',
      );
      final createdBundles = <_FakeDependencyBundle>[];
      final controller = AppBootstrapController<_FakeDependencyBundle>(
        config: const ApiConfig(seedBaseUrl: 'https://seed.example.com'),
        configStorage: store,
        dependenciesFactory: (String baseUrl) {
          final bundle = _FakeDependencyBundle(baseUrl);
          createdBundles.add(bundle);
          return bundle;
        },
      );

      await controller.initialize();

      expect(controller.backendBaseUrl, 'https://example.com/live-recorder');
      expect(createdBundles, hasLength(1));
      expect(
        createdBundles.single.baseUrl,
        'https://example.com/live-recorder',
      );
      expect(createdBundles.single.session.restoreCount, 1);
    });

    test(
      'does not rebuild dependencies when backend address is unchanged',
      () async {
        final store = _FakeBackendConfigStore(
          storedBaseUrl: 'https://example.com/api',
        );
        final createdBundles = <_FakeDependencyBundle>[];
        final controller = AppBootstrapController<_FakeDependencyBundle>(
          config: const ApiConfig(),
          configStorage: store,
          dependenciesFactory: (String baseUrl) {
            final bundle = _FakeDependencyBundle(baseUrl);
            createdBundles.add(bundle);
            return bundle;
          },
        );

        await controller.initialize();
        final changed = await controller.updateBackendBaseUrl(
          'https://example.com/api/',
        );

        expect(changed, isFalse);
        expect(createdBundles, hasLength(1));
        expect(createdBundles.single.session.clearLocalSessionCount, 0);
      },
    );

    test(
      'rebuilds dependencies and clears session when backend changes',
      () async {
        final store = _FakeBackendConfigStore(
          storedBaseUrl: 'https://example.com/api',
        );
        final createdBundles = <_FakeDependencyBundle>[];
        final controller = AppBootstrapController<_FakeDependencyBundle>(
          config: const ApiConfig(),
          configStorage: store,
          dependenciesFactory: (String baseUrl) {
            final bundle = _FakeDependencyBundle(baseUrl);
            createdBundles.add(bundle);
            return bundle;
          },
        );

        await controller.initialize();
        final firstBundle = createdBundles.single;

        final changed = await controller.updateBackendBaseUrl(
          'https://new.example.com/root/',
        );

        expect(changed, isTrue);
        expect(store.storedBaseUrl, 'https://new.example.com/root');
        expect(firstBundle.session.clearLocalSessionCount, 1);
        expect(firstBundle.isDisposed, isTrue);
        expect(createdBundles, hasLength(2));
        expect(createdBundles.last.baseUrl, 'https://new.example.com/root');
        expect(createdBundles.last.session.restoreCount, 1);
        expect(controller.backendBaseUrl, 'https://new.example.com/root');
      },
    );

    test('surfaces a retry when the startup restore times out', () async {
      final store = _FakeBackendConfigStore(
        storedBaseUrl: 'https://example.com',
      );
      final createdBundles = <_HangingDependencyBundle>[];
      final controller = AppBootstrapController<_HangingDependencyBundle>(
        config: const ApiConfig(),
        configStorage: store,
        dependenciesFactory: (String baseUrl) {
          final bundle = _HangingDependencyBundle();
          createdBundles.add(bundle);
          return bundle;
        },
        restoreTimeout: const Duration(milliseconds: 30),
      );

      await controller.initialize();

      expect(controller.isInitializing, isFalse);
      expect(controller.initializationErrorMessage, '启动恢复超时，请检查后端连接后重试');
      expect(controller.dependencies, isNull);
      expect(createdBundles, hasLength(1));
      expect(createdBundles.single.isDisposed, isTrue);
    });
  });
}

class _FakeBackendConfigStore implements BackendConfigStore {
  _FakeBackendConfigStore({this.storedBaseUrl});

  String? storedBaseUrl;

  @override
  Future<void> clear() async {
    storedBaseUrl = null;
  }

  @override
  Future<String?> readBackendBaseUrl() async => storedBaseUrl;

  @override
  Future<void> writeBackendBaseUrl(String baseUrl) async {
    storedBaseUrl = baseUrl;
  }
}

class _FakeDependencyBundle implements AppDependencyBundle {
  _FakeDependencyBundle(this.baseUrl);

  final String baseUrl;
  final _FakeSessionController session = _FakeSessionController();
  bool isDisposed = false;

  @override
  SessionControllerHandle get sessionController => session;

  @override
  void dispose() {
    isDisposed = true;
    session.dispose();
  }
}

class _FakeSessionController extends ChangeNotifier
    implements SessionControllerHandle {
  int restoreCount = 0;
  int clearLocalSessionCount = 0;

  @override
  bool get isLoggedIn => false;

  @override
  bool get isRestoring => false;

  @override
  Future<void> clearLocalSession() async {
    clearLocalSessionCount += 1;
  }

  @override
  Future<void> restore() async {
    restoreCount += 1;
  }
}

class _HangingDependencyBundle implements AppDependencyBundle {
  final _HangingSessionController session = _HangingSessionController();
  bool isDisposed = false;

  @override
  SessionControllerHandle get sessionController => session;

  @override
  void dispose() {
    isDisposed = true;
    session.dispose();
  }
}

/// Simulates a startup restore that never comes back because the backend hangs.
class _HangingSessionController extends ChangeNotifier
    implements SessionControllerHandle {
  final Completer<void> _restore = Completer<void>();

  @override
  bool get isLoggedIn => false;

  @override
  bool get isRestoring => true;

  @override
  Future<void> clearLocalSession() async {}

  @override
  Future<void> restore() => _restore.future;
}
