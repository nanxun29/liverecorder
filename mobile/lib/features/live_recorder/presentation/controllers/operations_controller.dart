import 'package:flutter/foundation.dart';
import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/polling/polling_controller.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/operations_repository.dart';

/// Follows the cancellable backend operation jobs.
///
/// Polling starts as soon as a job is tracked, runs every [pollInterval] while
/// at least one tracked job is non-terminal, and stops on its own once every
/// tracked job settled or could not be resolved anymore.
class OperationsController extends ChangeNotifier {
  OperationsController({
    required OperationsRepository operationsRepository,
    this.pollInterval = const Duration(seconds: 2),
    this.pollTimeout = const Duration(seconds: 10),
  }) : _operationsRepository = operationsRepository {
    _polling = PollingController(
      interval: pollInterval,
      tickTimeout: pollTimeout,
      onTick: _handleTick,
    );
  }

  final OperationsRepository _operationsRepository;
  final Duration pollInterval;
  final Duration pollTimeout;

  late final PollingController _polling;
  final CancelToken _lifecycleToken = CancelToken();

  final Map<String, OperationJob> _jobs = <String, OperationJob>{};
  final Map<String, void Function(OperationJob job)> _settledCallbacks =
      <String, void Function(OperationJob job)>{};
  final Set<String> _trackedIds = <String>{};
  final Set<String> _cleanupIds = <String>{};

  bool isLoading = false;
  String? errorMessage;
  bool _disposed = false;

  List<OperationJob> get jobs => List<OperationJob>.unmodifiable(_jobs.values);

  List<OperationJob> get activeJobs => _jobs.values
      .where((OperationJob job) => !job.isTerminal)
      .toList(growable: false);

  bool get hasActiveJobs =>
      _jobs.values.any((OperationJob job) => !job.isTerminal);

  bool get isPolling => _polling.isActive;

  OperationJob? jobById(String id) => _jobs[id];

  /// Re-arms the polling loop when something is still running.
  void resume() {
    if (_disposed || _trackedIds.isEmpty) {
      return;
    }
    _polling.setActive(true);
  }

  void pause() => _polling.pause();

  void cancelInFlight() => _polling.cancelInFlight();

  /// Registers [job] for progress tracking and starts polling when needed.
  void track(OperationJob job, {void Function(OperationJob job)? onSettled}) {
    if (_disposed || job.id.isEmpty) {
      return;
    }

    _jobs[job.id] = job;
    if (onSettled != null) {
      _settledCallbacks[job.id] = onSettled;
    }

    if (job.isTerminal) {
      _trackedIds.remove(job.id);
      _notify();
      _settledCallbacks.remove(job.id)?.call(job);
      return;
    }

    _trackedIds.add(job.id);
    _notify();
    _polling.setActive(true);
  }

  /// Tracks a job from the legacy cleanup queue (`CleanupOperation` shape).
  void trackCleanupOperation(
    CleanupOperation operation, {
    void Function(OperationJob job)? onSettled,
  }) {
    if (operation.id.isEmpty) {
      return;
    }
    _cleanupIds.add(operation.id);
    track(operation.toOperationJob(), onSettled: onSettled);
  }

  Future<OperationJob> cancel(String id, {ApiRequestOptions? options}) async {
    final OperationJob job = await _operationsRepository.cancel(
      id,
      options: options,
    );
    _applyCancellationResult(id, job);
    return job;
  }

  Future<OperationJob> cancelCleanup(
    String id, {
    ApiRequestOptions? options,
  }) async {
    final OperationJob job = await _operationsRepository.cancelCleanup(
      id,
      options: options,
    );
    _applyCancellationResult(id, job);
    return job;
  }

  /// Cancels through the endpoint that matches how the job was tracked.
  Future<OperationJob> cancelJob(String id, {ApiRequestOptions? options}) {
    if (_cleanupIds.contains(id)) {
      return cancelCleanup(id, options: options);
    }
    return cancel(id, options: options);
  }

  /// Manual refresh, used when a page becomes visible again.
  Future<void> refresh({bool silent = false}) async {
    if (_disposed) {
      return;
    }

    if (!silent) {
      isLoading = true;
      errorMessage = null;
      _notify();
    }

    try {
      await _collect(cancelToken: _lifecycleToken);
    } finally {
      if (!silent && !_disposed) {
        isLoading = false;
        _notify();
      }
    }
  }

  Future<void> _handleTick() async {
    if (_trackedIds.isEmpty) {
      _polling.setActive(false);
      return;
    }

    await _collect(cancelToken: _polling.currentToken);
  }

  Future<void> _collect({CancelToken? cancelToken}) async {
    final ApiRequestOptions options = ApiRequestOptions(
      cancelToken: cancelToken,
      timeout: pollTimeout,
    );

    try {
      final List<OperationJob> active = await _operationsRepository.listActive(
        options: options,
      );
      final Set<String> activeIds = <String>{};
      for (final OperationJob job in active) {
        _jobs[job.id] = job;
        activeIds.add(job.id);
      }

      final List<String> missing = _trackedIds
          .where((String id) => !activeIds.contains(id))
          .toList(growable: false);
      final List<String> unresolvedIds = <String>[];
      for (final String id in missing) {
        OperationJob? resolved;
        try {
          resolved = await _operationsRepository.getById(id, options: options);
        } catch (_) {
          // The job may live in the cleanup queue and not be exposed here; the
          // last known snapshot stays on screen instead of failing the poll.
          resolved = null;
        }
        if (resolved == null) {
          unresolvedIds.add(id);
        } else {
          _jobs[id] = resolved;
        }
      }

      errorMessage = null;
      _notify();
      _settleFinishedJobs(unresolvedIds: unresolvedIds);
    } on ApiCancelledException {
      // Cancelled polls are expected; the polling controller owns the state.
    } on ApiException catch (error) {
      errorMessage = apiErrorMessage(error);
      _notify();
    } catch (error) {
      errorMessage = apiErrorMessage(error);
      _notify();
    }
  }

  void _settleFinishedJobs({required List<String> unresolvedIds}) {
    final List<String> settledIds = <String>[];
    for (final String id in _trackedIds.toList(growable: false)) {
      final OperationJob? job = _jobs[id];
      if (job != null && job.isTerminal) {
        settledIds.add(id);
      } else if (unresolvedIds.contains(id)) {
        settledIds.add(id);
      }
    }

    for (final String id in settledIds) {
      _trackedIds.remove(id);
      final void Function(OperationJob job)? callback = _settledCallbacks
          .remove(id);
      final OperationJob? job = _jobs[id];
      if (callback != null && job != null) {
        callback(job);
      }
    }

    if (_trackedIds.isEmpty) {
      _polling.setActive(false);
    }
  }

  void _applyCancellationResult(String requestedId, OperationJob job) {
    final OperationJob effective = job.id.isEmpty
        ? (_jobs[requestedId] ??
                  OperationJob(id: requestedId, kind: '', status: 'running'))
              .copyWith(cancelRequestedAt: DateTime.now().toIso8601String())
        : job;

    _jobs[effective.id] = effective;

    if (effective.isTerminal) {
      _trackedIds.remove(effective.id);
      _notify();
      _settledCallbacks.remove(effective.id)?.call(effective);
      return;
    }

    _trackedIds.add(effective.id);
    _notify();
    _polling.setActive(true);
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
    _polling.dispose();
    _trackedIds.clear();
    _settledCallbacks.clear();
    super.dispose();
  }
}
