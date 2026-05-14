import 'package:flutter/widgets.dart';
import 'package:live_recorder_mobile/app/app.dart';
import 'package:live_recorder_mobile/core/config/api_config.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  runApp(
    LiveRecorderBootstrap(
      config: ApiConfig.fromEnvironment(),
    ),
  );
}

