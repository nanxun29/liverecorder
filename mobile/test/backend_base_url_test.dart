import 'package:flutter_test/flutter_test.dart';
import 'package:live_recorder_mobile/core/utils/backend_base_url.dart';

void main() {
  group('normalizeBackendBaseUrl', () {
    test('trims and removes trailing slash while preserving subpath', () {
      final value = normalizeBackendBaseUrl(
        '  https://example.com/live-recorder/  ',
      );

      expect(value, 'https://example.com/live-recorder');
    });

    test('rejects non-http schemes', () {
      expect(
        () => normalizeBackendBaseUrl('ftp://example.com'),
        throwsA(
          isA<FormatException>().having(
            (FormatException error) => error.message,
            'message',
            '请输入以 http:// 或 https:// 开头的完整地址',
          ),
        ),
      );
    });
  });
}
