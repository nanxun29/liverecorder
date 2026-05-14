import 'package:flutter_test/flutter_test.dart';
import 'package:live_recorder_mobile/core/utils/path_utils.dart';
import 'package:live_recorder_mobile/core/utils/recovery_formatters.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

void main() {
  group('deriveRelativeMediaPath', () {
    test('returns relative path when file is under output root', () {
      final value = deriveRelativeMediaPath(
        outputRoot: r'C:\records',
        outputFilePath: r'C:\records\2026\demo.mp4',
      );

      expect(value, '2026/demo.mp4');
    });

    test('blocks unsafe traversal paths', () {
      final value = deriveRelativeMediaPath(
        outputRoot: '/records',
        outputFilePath: '../secret.mp4',
      );

      expect(value, isNull);
    });
  });

  group('SystemSettings', () {
    test('parses retentionTaskStatuses from int list', () {
      final settings = SystemSettings.fromJson(<String, dynamic>{
        'retentionTaskStatuses': <int>[4, 5, 6],
      });

      expect(settings.retentionTaskStatuses, <int>[4, 5, 6]);
    });
  });

  group('storage labels', () {
    test('maps raw english storage health to friendly chinese label', () {
      const storage = StorageGuardStatus(
        isEnabled: true,
        hasEnoughSpace: true,
        checkedPath: '/records',
        availableBytes: 0,
        requiredBytes: 0,
        message: 'storage is available',
      );

      expect(formatStorageHealthLabel(storage), '空间充足');
      expect(formatStorageUsageLabel(storage), '空间充足');
    });

    test('formats available and required capacity when bytes exist', () {
      const storage = StorageGuardStatus(
        isEnabled: true,
        hasEnoughSpace: false,
        checkedPath: '/records',
        availableBytes: 1024 * 1024 * 1024,
        requiredBytes: 512 * 1024 * 1024,
        message: '',
      );

      expect(formatStorageHealthLabel(storage), '空间不足');
      expect(
        formatStorageUsageLabel(storage),
        '可用 1.00 GB / 需保留 512.00 MB',
      );
    });
  });
}
