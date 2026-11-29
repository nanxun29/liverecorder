import 'package:flutter_test/flutter_test.dart';
import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/operations_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/operations_controller.dart';

void main() {
  group('OperationsController', () {
    test('track() polls until the job settles and then stops', () async {
      final repository = _FakeOperationsRepository();
      const OperationJob running = OperationJob(
        id: 'op-1',
        kind: 'media.transcodeFile',
        status: 'running',
        progressPercent: 10,
        canCancel: true,
      );
      const OperationJob succeeded = OperationJob(
        id: 'op-1',
        kind: 'media.transcodeFile',
        status: 'succeeded',
        progressPercent: 100,
      );
      repository.responses.addAll(<List<OperationJob>>[
        <OperationJob>[running],
        <OperationJob>[succeeded],
      ]);

      final controller = OperationsController(
        operationsRepository: repository,
        pollInterval: const Duration(milliseconds: 20),
        pollTimeout: const Duration(milliseconds: 500),
      );

      OperationJob? settled;
      controller.track(running, onSettled: (OperationJob job) => settled = job);

      expect(controller.isPolling, isTrue);
      expect(controller.activeJobs, hasLength(1));

      await Future<void>.delayed(const Duration(milliseconds: 150));

      expect(settled?.status, 'succeeded');
      expect(controller.activeJobs, isEmpty);
      expect(controller.isPolling, isFalse);

      controller.dispose();
    });

    test(
      'track() on an already terminal job settles immediately without polling',
      () {
        final repository = _FakeOperationsRepository();
        final controller = OperationsController(
          operationsRepository: repository,
          pollInterval: const Duration(milliseconds: 20),
        );

        OperationJob? settled;
        controller.track(
          const OperationJob(
            id: 'op-2',
            kind: 'recordTasks.delete',
            status: 'failed',
            errorMessage: '磁盘错误',
          ),
          onSettled: (OperationJob job) => settled = job,
        );

        expect(settled?.errorMessage, '磁盘错误');
        expect(controller.isPolling, isFalse);
        expect(controller.activeJobs, isEmpty);

        controller.dispose();
      },
    );

    test(
      'cancelCleanup() uses the cleanup endpoint and keeps tracking',
      () async {
        final repository = _FakeOperationsRepository();
        const OperationJob cancelled = OperationJob(
          id: 'cleanup-1',
          kind: 'cleanup.retention',
          status: 'running',
          cancelRequestedAt: '2026-01-01T00:00:00Z',
          canCancel: false,
        );
        repository.cleanupCancelResult = cancelled;

        final controller = OperationsController(
          operationsRepository: repository,
          pollInterval: const Duration(seconds: 30),
        );

        final OperationJob updated = await controller.cancelCleanup(
          'cleanup-1',
        );

        expect(repository.cleanupCancelCalls, <String>['cleanup-1']);
        expect(updated.isCancellationRequested, isTrue);
        expect(controller.jobById('cleanup-1'), isNotNull);

        controller.dispose();
      },
    );

    test(
      'trackCleanupOperation() projects the cleanup shape onto job tracking',
      () {
        final repository = _FakeOperationsRepository();
        final controller = OperationsController(
          operationsRepository: repository,
          pollInterval: const Duration(milliseconds: 20),
        );

        controller.trackCleanupOperation(
          const CleanupOperation(
            id: 'cleanup-2',
            kind: 'cleanup.retention',
            status: 'running',
            errorMessage: null,
            warnings: <String>['只剩 1 个候选'],
            canCancel: true,
          ),
        );

        final OperationJob? job = controller.jobById('cleanup-2');
        expect(job, isNotNull);
        expect(job!.kind, 'cleanup.retention');
        expect(job.warnings, <String>['只剩 1 个候选']);
        expect(job.canRequestCancel, isTrue);
        expect(controller.activeJobs, hasLength(1));

        controller.dispose();
      },
    );

    test('refresh() records a network failure and clears isLoading', () async {
      final repository = _FakeOperationsRepository()
        ..failWith = const ApiException(
          message: '后端不可用',
          kind: ApiExceptionKind.network,
        );
      final controller = OperationsController(
        operationsRepository: repository,
        pollInterval: const Duration(milliseconds: 20),
      );

      await controller.refresh();

      expect(controller.errorMessage, '后端不可用');
      expect(controller.isLoading, isFalse);

      controller.dispose();
    });
  });
}

class _FakeOperationsRepository extends OperationsRepository {
  _FakeOperationsRepository()
    : super(
        ApiClient(
          baseUrl: 'https://example.com',
          tokenProvider: () => null,
          onUnauthorized: () async {},
        ),
      );

  final List<List<OperationJob>> responses = <List<OperationJob>>[];
  final List<String> cleanupCancelCalls = <String>[];
  int listCallCount = 0;
  ApiException? failWith;
  OperationJob? cleanupCancelResult;

  @override
  Future<List<OperationJob>> listActive({
    int take = 50,
    ApiRequestOptions? options,
  }) async {
    final ApiException? failure = failWith;
    if (failure != null) {
      throw failure;
    }
    if (responses.isEmpty) {
      return const <OperationJob>[];
    }
    final int index = listCallCount < responses.length
        ? listCallCount
        : responses.length - 1;
    listCallCount += 1;
    return responses[index];
  }

  @override
  Future<OperationJob> getById(String id, {ApiRequestOptions? options}) async {
    return OperationJob(id: id, kind: 'unknown', status: 'succeeded');
  }

  @override
  Future<OperationJob> cancelCleanup(
    String id, {
    ApiRequestOptions? options,
  }) async {
    cleanupCancelCalls.add(id);
    return cleanupCancelResult ??
        OperationJob(id: id, kind: 'cleanup.retention', status: 'cancelled');
  }
}
