import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:live_recorder_mobile/app/app_bootstrap_controller.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/backend_setup_page.dart';

void main() {
  testWidgets('prefills setup page with seed backend address', (WidgetTester tester) async {
    final handle = _FakeBackendConfigHandle(
      seedBaseUrl: 'https://seed.example.com/live-recorder',
      currentBackendBaseUrl: '',
    );

    await tester.pumpWidget(
      MaterialApp(
        home: BackendSetupPage(
          bootstrapController: handle,
        ),
      ),
    );

    final textField = tester.widget<TextField>(find.byType(TextField));
    expect(textField.controller?.text, 'https://seed.example.com/live-recorder');
  });

  testWidgets('shows validation error for invalid backend address', (WidgetTester tester) async {
    final handle = _FakeBackendConfigHandle();

    await tester.pumpWidget(
      MaterialApp(
        home: BackendSetupPage(
          bootstrapController: handle,
        ),
      ),
    );

    await tester.enterText(find.byType(TextField), 'ftp://example.com');
    await tester.tap(find.text('保存并继续'));
    await tester.pump();

    expect(find.text('请输入以 http:// 或 https:// 开头的完整地址'), findsOneWidget);
    expect(handle.savedValues, isEmpty);
  });
}

class _FakeBackendConfigHandle extends ChangeNotifier implements BackendConfigHandle {
  _FakeBackendConfigHandle({
    this.seedBaseUrl = '',
    this.currentBackendBaseUrl = '',
  });

  final String currentBackendBaseUrl;
  final List<String> savedValues = <String>[];

  @override
  final String seedBaseUrl;

  @override
  String? get backendBaseUrl => currentBackendBaseUrl.isEmpty ? null : currentBackendBaseUrl;

  @override
  bool get hasConfiguredBackend => backendBaseUrl != null;

  @override
  String? get initializationErrorMessage => null;

  @override
  bool get isInitializing => false;

  @override
  Future<void> initialize() async {}

  @override
  Future<void> saveInitialBackendBaseUrl(String rawValue) async {
    savedValues.add(rawValue);
  }

  @override
  Future<bool> updateBackendBaseUrl(String rawValue) async => false;
}
