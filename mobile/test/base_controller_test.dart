import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/main_controllers.dart';

void main() {
  group('BaseController.runLoad', () {
    test(
      'cancelCurrent() clears isLoading and aborts the in-flight load',
      () async {
        final controller = _BlockingController();
        final Future<void> pending = controller.load();

        await Future<void>.delayed(Duration.zero);
        expect(controller.isLoading, isTrue);
        expect(controller.canCancel, isTrue);
        expect(controller.activeCancelToken, isNotNull);

        controller.cancelCurrent();

        expect(controller.isLoading, isFalse);
        expect(controller.canCancel, isFalse);
        expect(controller.errorMessage, isNull);

        await pending;

        expect(controller.isLoading, isFalse);
        expect(controller.value, isNull);
        expect(controller.errorMessage, isNull);
      },
    );

    test('dispose() cancels the in-flight load', () async {
      final controller = _BlockingController();
      final Future<void> pending = controller.load();

      await Future<void>.delayed(Duration.zero);
      expect(controller.canCancel, isTrue);

      controller.dispose();
      await pending;

      expect(controller.canCancel, isFalse);
      expect(controller.isLoading, isFalse);
      expect(controller.value, isNull);
    });

    test(
      'a superseded response is discarded by the generation guard',
      () async {
        final controller = _GenerationController();
        final Completer<void> gate = Completer<void>();

        final Future<void> stale = controller.loadStale('旧数据', gate);
        await Future<void>.delayed(Duration.zero);
        await controller.loadFresh('新数据');

        expect(controller.value, '新数据');
        expect(controller.errorMessage, isNull);
        expect(controller.isLoading, isFalse);

        gate.complete();
        await stale;

        // The outdated write and the outdated failure are both dropped.
        expect(controller.value, '新数据');
        expect(controller.errorMessage, isNull);
        expect(controller.isLoading, isFalse);
      },
    );

    test('runLoad surfaces 超时 copy and clears isLoading', () async {
      final controller = _TimeoutController();

      await controller.loadWithTimeout(const Duration(milliseconds: 20));

      expect(controller.errorMessage, '请求超时，请稍后重试');
      expect(controller.isLoading, isFalse);
      expect(controller.canCancel, isFalse);
    });

    test(
      'an ApiTimeoutException from the network layer keeps its own copy',
      () async {
        final controller = _NetworkTimeoutController();

        await controller.loadNetworkTimeout();

        expect(controller.errorMessage, '请求超时，请稍后重试');
        expect(controller.isLoading, isFalse);
      },
    );

    test('cancelCurrent() is a no-op when nothing is running', () {
      final controller = _BlockingController();

      expect(controller.canCancel, isFalse);
      controller.cancelCurrent();
      expect(controller.isLoading, isFalse);
      expect(controller.errorMessage, isNull);
    });
  });
}

class _BlockingController extends BaseController {
  String? value;

  Future<void> load() {
    return runLoad(() async {
      final CancelToken? token = activeCancelToken;
      await Future.any<void>(<Future<void>>[
        Completer<void>().future,
        token!.whenCancelled.then<void>(
          (void _) => throw const ApiCancelledException(),
        ),
      ]);
      value = 'done';
    });
  }
}

class _GenerationController extends BaseController {
  String? value;

  Future<void> loadStale(String next, Completer<void> gate) {
    return runLoad(() async {
      final int generation = currentGeneration;
      await gate.future;
      applyIfCurrent(generation, () => value = next);
      throw const ApiException(message: '旧调用失败');
    });
  }

  Future<void> loadFresh(String next) {
    return runLoad(() async {
      value = next;
    });
  }
}

class _TimeoutController extends BaseController {
  Future<void> loadWithTimeout(Duration timeout) {
    return runLoad(() => Completer<void>().future, timeout: timeout);
  }
}

class _NetworkTimeoutController extends BaseController {
  Future<void> loadNetworkTimeout() {
    return runLoad(() async {
      throw const ApiTimeoutException();
    });
  }
}
