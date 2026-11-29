import 'dart:convert';
import 'dart:io';

import 'package:path_provider/path_provider.dart';

class SessionStorage {
  Future<Map<String, dynamic>?> read() async {
    final file = await _sessionFile();
    if (!await file.exists()) {
      return null;
    }

    final content = await file.readAsString();
    if (content.trim().isEmpty) {
      return null;
    }

    return jsonDecode(content) as Map<String, dynamic>;
  }

  Future<void> write(Map<String, dynamic> payload) async {
    final file = await _sessionFile();
    await file.create(recursive: true);
    await file.writeAsString(jsonEncode(payload));
  }

  Future<void> clear() async {
    final file = await _sessionFile();
    if (await file.exists()) {
      await file.delete();
    }
  }

  Future<File> _sessionFile() async {
    final directory = await getApplicationSupportDirectory();
    return File(
      '${directory.path}${Platform.pathSeparator}live_recorder_session.json',
    );
  }
}
