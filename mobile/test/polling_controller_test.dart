import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/polling/polling_controller.dart';

void main() {
  group('PollingController', () {
    test('pause() stops the ticks and resume() restarts them', () async {
      var ticks = 0;
      final polling = PollingController(
        interval: const Duration(milliseconds: 20),
        onTick: () async {
          ticks += 1;
        },
      );

      polling.setActive(true);
      await Future<void>.delayed(const Duration(milliseconds: 70));

      expect(ticks, greaterThan(0));
      expect(polling.isActive, isTrue);

      final int beforePause = ticks;
      polling.pause();
      expect(polling.isPaused, isTrue);

      await Future<void>.delayed(const Duration(milliseconds: 70));
      expect(ticks, beforePause);

      polling.resume();
      expect(polling.isPaused, isFalse);

      await Future<void>.delayed(const Duration(milliseconds: 70));
      expect(ticks, greaterThan(beforePause));

      polling.dispose();
    });

    test('setActive(false) cancels the in-flight tick token', () async {
      CancelToken? inlineToken;
      var started = 0;

      late final PollingController polling;
      polling = PollingController(
        interval: const Duration(seconds: 30),
        tickTimeout: const Duration(milliseconds: 200),
        onTick: () async {
          started += 1;
          inlineToken = polling.currentToken;
          await inlineToken!.whenCancelled;
        },
      );

      polling.setActive(true);
      await Future<void>.delayed(const Duration(milliseconds: 10));

      expect(started, 1);
      expect(inlineToken, isNotNull);
      expect(inlineToken!.isCancelled, isFalse);

      polling.setActive(false);

      expect(inlineToken!.isCancelled, isTrue);
      expect(polling.isActive, isFalse);

      await Future<void>.delayed(const Duration(milliseconds: 60));
      expect(started, 1);

      polling.dispose();
    });

    test(
      'cancelInFlight() abandons the running tick and bumps the generation',
      () async {
        late final PollingController polling;
        polling = PollingController(
          interval: const Duration(seconds: 30),
          tickTimeout: const Duration(milliseconds: 200),
          onTick: () async {
            await polling.currentToken!.whenCancelled;
          },
        );

        polling.setActive(true);
        await Future<void>.delayed(const Duration(milliseconds: 10));

        final int before = polling.generation;
        final CancelToken? runningToken = polling.currentToken;

        polling.cancelInFlight();

        expect(polling.generation, greaterThan(before));
        expect(runningToken!.isCancelled, isTrue);
        expect(polling.isBusy, isFalse);
        expect(polling.isCurrentGeneration(before), isFalse);

        polling.dispose();
      },
    );

    test('a tick that overruns its budget does not stop the loop', () async {
      var started = 0;
      final polling = PollingController(
        interval: const Duration(milliseconds: 20),
        tickTimeout: const Duration(milliseconds: 10),
        onTick: () async {
          started += 1;
          await Completer<void>().future;
        },
      );

      polling.setActive(true);
      await Future<void>.delayed(const Duration(milliseconds: 140));
      polling.dispose();

      expect(started, greaterThan(1));
    });

    test('dispose() stops scheduling and cancels the in-flight tick', () async {
      var started = 0;
      CancelToken? inlineToken;

      late final PollingController polling;
      polling = PollingController(
        interval: const Duration(milliseconds: 20),
        tickTimeout: const Duration(milliseconds: 200),
        onTick: () async {
          started += 1;
          inlineToken = polling.currentToken;
          await inlineToken!.whenCancelled;
        },
      );

      polling.setActive(true);
      await Future<void>.delayed(const Duration(milliseconds: 10));
      final int startedBeforeDispose = started;

      polling.dispose();
      expect(inlineToken!.isCancelled, isTrue);

      await Future<void>.delayed(const Duration(milliseconds: 80));
      expect(started, startedBeforeDispose);
      expect(polling.isActive, isFalse);
    });
  });
}
