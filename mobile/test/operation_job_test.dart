import 'package:flutter_test/flutter_test.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

void main() {
  group('OperationJob', () {
    test('parses the backend job contract', () {
      final OperationJob job = OperationJob.fromJson(<String, dynamic>{
        'id': 'job-1',
        'kind': 'media.transcodeFile',
        'status': 'running',
        'stage': '转码中',
        'message': '正在处理 1/3',
        'progressCurrent': 12.0,
        'progressTotal': 100.0,
        'progressPercent': 12.0,
        'progressUnit': '%',
        'warnings': <String>['源文件缺少音轨'],
        'errorMessage': null,
        'result': <String, dynamic>{'outputPath': 'a.mp4'},
        'createdAt': '2026-01-01T00:00:00Z',
        'startedAt': null,
        'completedAt': null,
        'cancelRequestedAt': null,
        'canCancel': true,
      });

      expect(job.id, 'job-1');
      expect(job.stage, '转码中');
      expect(job.warnings, <String>['源文件缺少音轨']);
      expect(job.result?['outputPath'], 'a.mp4');
      expect(job.isTerminal, isFalse);
      expect(job.canRequestCancel, isTrue);
      expect(job.progressFraction, closeTo(0.12, 0.0001));
      expect(job.progressLabel, '12%');
      expect(job.statusLabel, '进行中');
      expect(job.kindLabel, '视频转码');
    });

    test(
      'is indeterminate while the backend reports no measurable progress',
      () {
        const OperationJob job = OperationJob(
          id: 'job-2',
          kind: 'recordTasks.upload',
          status: 'queued',
        );

        expect(job.isIndeterminate, isTrue);
        expect(job.progressFraction, isNull);
        expect(job.progressLabel, '处理中');
      },
    );

    test('treats succeeded, failed and cancelled as terminal', () {
      for (final String status in <String>[
        'succeeded',
        'failed',
        'cancelled',
      ]) {
        final OperationJob job = OperationJob(
          id: 'x',
          kind: 'k',
          status: status,
        );
        expect(job.isTerminal, isTrue, reason: status);
        expect(job.isActive, isFalse, reason: status);
      }
      for (final String status in <String>[
        'queued',
        'running',
        'unknown-status',
      ]) {
        final OperationJob job = OperationJob(
          id: 'x',
          kind: 'k',
          status: status,
        );
        expect(job.isTerminal, isFalse, reason: status);
      }
    });

    test('reports a pending cancellation request', () {
      final OperationJob job = OperationJob(
        id: 'job-3',
        kind: 'cleanup.retention',
        status: 'running',
        cancelRequestedAt: '2026-01-01T00:00:05Z',
        canCancel: true,
      );

      expect(job.isCancellationRequested, isTrue);
      expect(job.canRequestCancel, isFalse);
    });
  });

  group('CleanupOperation', () {
    test('exposes the new cancel fields and projects onto OperationJob', () {
      final CleanupOperation operation =
          CleanupOperation.fromJson(<String, dynamic>{
            'id': 'cleanup-1',
            'kind': 'cleanup.retention',
            'status': 'running',
            'warnings': <String>[],
            'canCancel': true,
          });

      expect(operation.canRequestCancel, isTrue);
      expect(operation.isTerminal, isFalse);

      final OperationJob job = operation.toOperationJob();
      expect(job.id, 'cleanup-1');
      expect(job.kind, 'cleanup.retention');
      expect(job.status, 'running');
      expect(job.canRequestCancel, isTrue);
    });
  });
}
