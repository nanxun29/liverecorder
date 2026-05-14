import 'dart:convert';
import 'dart:io';

import 'package:path_provider/path_provider.dart';

abstract interface class BackendConfigStore {
  Future<String?> readBackendBaseUrl();
  Future<void> writeBackendBaseUrl(String baseUrl);
  Future<void> clear();
}

class AppConfigStorage implements BackendConfigStore {
  @override
  Future<String?> readBackendBaseUrl() async {
    final file = await _configFile();
    if (!await file.exists()) {
      return null;
    }

    final content = await file.readAsString();
    if (content.trim().isEmpty) {
      return null;
    }

    final payload = jsonDecode(content);
    if (payload is! Map<String, dynamic>) {
      return null;
    }

    final value = payload['backendBaseUrl']?.toString().trim();
    if (value == null || value.isEmpty) {
      return null;
    }
    return value;
  }

  @override
  Future<void> writeBackendBaseUrl(String baseUrl) async {
    final file = await _configFile();
    await file.create(recursive: true);
    await file.writeAsString(
      jsonEncode(<String, dynamic>{
        'backendBaseUrl': baseUrl,
      }),
    );
  }

  @override
  Future<void> clear() async {
    final file = await _configFile();
    if (await file.exists()) {
      await file.delete();
    }
  }

  Future<File> _configFile() async {
    final directory = await getApplicationSupportDirectory();
    return File('${directory.path}${Platform.pathSeparator}live_recorder_app_config.json');
  }
}
