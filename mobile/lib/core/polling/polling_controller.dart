import 'dart:async';

class PollingController {
  PollingController({
    required Duration interval,
    required Future<void> Function() onTick,
  })  : _interval = interval,
        _onTick = onTick;

  final Duration _interval;
  final Future<void> Function() _onTick;

  Timer? _timer;
  bool _active = false;
  bool _busy = false;

  void setActive(bool active) {
    if (_active == active) {
      return;
    }

    _active = active;
    if (_active) {
      _schedule();
      triggerNow();
    } else {
      _timer?.cancel();
      _timer = null;
    }
  }

  void triggerNow() {
    if (!_active || _busy) {
      return;
    }

    _tick();
  }

  Future<void> _tick() async {
    _busy = true;
    try {
      await _onTick();
    } finally {
      _busy = false;
      _schedule();
    }
  }

  void _schedule() {
    _timer?.cancel();
    if (!_active) {
      return;
    }

    _timer = Timer(_interval, () {
      if (_active && !_busy) {
        _tick();
      }
    });
  }

  void dispose() {
    _timer?.cancel();
  }
}

