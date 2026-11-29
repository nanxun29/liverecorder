import 'dart:async';

import 'package:live_recorder_mobile/core/network/cancel_token.dart';

/// Drives a repeating [onTick] callback with cancellation, pausing and
/// stale-tick protection.
///
/// Every tick receives its own [CancelToken] (read it through [currentToken]) so
/// the tick body can abort its in-flight HTTP work when the poll is paused,
/// deactivated or cancelled.
class PollingController {
  PollingController({
    required Duration interval,
    required Future<void> Function() onTick,
    Duration tickTimeout = const Duration(seconds: 30),
  }) : _interval = interval,
       _onTick = onTick,
       _tickTimeout = tickTimeout;

  final Duration _interval;
  final Future<void> Function() _onTick;
  final Duration _tickTimeout;

  Timer? _timer;
  CancelToken? _currentToken;
  bool _active = false;
  bool _paused = false;
  bool _busy = false;
  bool _disposed = false;
  int _generation = 0;

  bool get isActive => _active;
  bool get isPaused => _paused;
  bool get isBusy => _busy;

  /// Monotonic counter bumped on every new tick and on every cancellation.
  /// A tick that captured an older value is stale and must not write state.
  int get generation => _generation;

  /// Cancel token of the tick that is currently running, if any.
  CancelToken? get currentToken => _currentToken;

  /// Whether [generation] still refers to the newest tick.
  bool isCurrentGeneration(int generation) => generation == _generation;

  void setActive(bool active) {
    if (_active == active) {
      if (active && _paused) {
        _paused = false;
        _schedule();
        triggerNow();
      }
      return;
    }

    _active = active;
    if (_active) {
      _paused = false;
      _schedule();
      triggerNow();
    } else {
      _paused = false;
      _stop();
    }
  }

  /// Stops scheduling and aborts the in-flight tick without leaving the
  /// "active" state, so [resume] can pick the polling back up.
  void pause() {
    if (_paused || _disposed) {
      return;
    }
    _paused = true;
    _timer?.cancel();
    _timer = null;
    cancelInFlight();
  }

  void resume() {
    if (!_paused || _disposed) {
      return;
    }
    _paused = false;
    if (!_active) {
      return;
    }
    _schedule();
    triggerNow();
  }

  void triggerNow() {
    if (!_active || _paused || _busy || _disposed) {
      return;
    }
    _startTick();
  }

  /// Abandons the tick that is running right now: its token is cancelled, its
  /// eventual completion is ignored and the next tick can be scheduled.
  void cancelInFlight() {
    _generation += 1;
    final CancelToken? token = _currentToken;
    _currentToken = null;
    token?.cancel();
    _busy = false;
    _schedule();
  }

  void _startTick() {
    final int generation = ++_generation;
    final CancelToken token = CancelToken();
    _currentToken = token;
    _busy = true;

    unawaited(_runTick(generation, token));
  }

  Future<void> _runTick(int generation, CancelToken token) async {
    try {
      await _onTick().timeout(_tickTimeout);
    } on TimeoutException {
      // A tick that overran its budget is abandoned; the loop keeps going.
    } catch (_) {
      // Tick failures must never break the polling loop.
    } finally {
      if (generation == _generation) {
        _busy = false;
        if (identical(_currentToken, token)) {
          _currentToken = null;
        }
        _schedule();
      }
    }
  }

  void _stop() {
    _timer?.cancel();
    _timer = null;
    cancelInFlight();
  }

  void _schedule() {
    _timer?.cancel();
    _timer = null;
    if (!_active || _paused || _disposed) {
      return;
    }

    _timer = Timer(_interval, () {
      if (_active && !_paused && !_busy && !_disposed) {
        _startTick();
      }
    });
  }

  void dispose() {
    _disposed = true;
    _active = false;
    _paused = false;
    _timer?.cancel();
    _timer = null;
    _generation += 1;
    final CancelToken? token = _currentToken;
    _currentToken = null;
    token?.cancel();
    _busy = false;
  }
}
