import 'dart:async';

import 'api_exception.dart';

/// Cooperative cancellation primitive shared by the network layer, polling and
/// controllers.
///
/// Cancelling is idempotent and safe to call from any isolate-local context.
class CancelToken {
  CancelToken();

  final Completer<void> _completer = Completer<void>();
  bool _cancelled = false;

  bool get isCancelled => _cancelled;

  /// Completes once [cancel] has been called. Never completes otherwise, so
  /// callers must race it against real work instead of awaiting it directly.
  Future<void> get whenCancelled => _completer.future;

  void cancel() {
    if (_cancelled) {
      return;
    }
    _cancelled = true;
    _completer.complete();
  }

  /// Throws [ApiCancelledException] when this token has already been cancelled.
  void throwIfCancelled() {
    if (_cancelled) {
      throw const ApiCancelledException();
    }
  }
}
