import 'package:live_recorder_mobile/core/utils/path_utils.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/live_rooms_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/logs_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/media_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/recovery_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/recordings_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/settings_repository.dart';

import 'main_controllers.dart';

class RoomDetailController extends BaseController {
  RoomDetailController({
    required LiveRoomsRepository liveRoomsRepository,
    required RecordingsRepository recordingsRepository,
    required RecoveryRepository recoveryRepository,
    required this.roomId,
  })  : _liveRoomsRepository = liveRoomsRepository,
        _recordingsRepository = recordingsRepository,
        _recoveryRepository = recoveryRepository;

  final LiveRoomsRepository _liveRoomsRepository;
  final RecordingsRepository _recordingsRepository;
  final RecoveryRepository _recoveryRepository;
  final String roomId;

  LiveRoom? room;
  List<RecordSession> sessions = const <RecordSession>[];
  RecoveryOverview? recoveryOverview;

  @override
  bool get hasData => room != null || sessions.isNotEmpty;

  Future<void> refresh({bool silent = false}) {
    return runLoad(() async {
      final results = await Future.wait<dynamic>(<Future<dynamic>>[
        _liveRoomsRepository.getRoom(roomId),
        _recordingsRepository.listSessions(liveRoomId: roomId),
        _recoveryRepository.getOverview(),
      ]);
      room = results[0] as LiveRoom;
      sessions = results[1] as List<RecordSession>;
      recoveryOverview = results[2] as RecoveryOverview;
    }, silent: silent);
  }

  RecoverableLiveRoom? get recoveryInfo {
    try {
      return recoveryOverview?.liveRooms.firstWhere((RecoverableLiveRoom item) => item.liveRoomId == roomId);
    } catch (_) {
      return null;
    }
  }
}

class RecordingDetailController extends BaseController {
  RecordingDetailController({
    required RecordingsRepository recordingsRepository,
    required SettingsRepository settingsRepository,
    required MediaRepository mediaRepository,
    required this.taskId,
  })  : _recordingsRepository = recordingsRepository,
        _settingsRepository = settingsRepository,
        _mediaRepository = mediaRepository;

  final RecordingsRepository _recordingsRepository;
  final SettingsRepository _settingsRepository;
  final MediaRepository _mediaRepository;
  final String taskId;

  RecordTaskDetail? detail;
  SystemSettings? settings;

  @override
  bool get hasData => detail != null;

  Future<void> refresh({bool silent = false}) {
    return runLoad(() async {
      final results = await Future.wait<dynamic>(<Future<dynamic>>[
        _recordingsRepository.getTaskDetail(taskId),
        _settingsRepository.getSettings(),
      ]);
      detail = results[0] as RecordTaskDetail;
      settings = results[1] as SystemSettings;
    }, silent: silent);
  }

  Future<RecordPreviewTicket> createPreviewTicket() {
    return _recordingsRepository.createPreviewTicket(taskId);
  }

  Uri? get downloadUri {
    final task = detail?.task;
    if (task == null) {
      return null;
    }
    final relativePath = deriveRelativeMediaPath(
      outputRoot: settings?.outputRoot,
      outputFilePath: task.outputFilePath,
    );
    if (relativePath == null || relativePath.isEmpty) {
      return null;
    }
    return _mediaRepository.buildFileUri(relativePath: relativePath, download: true);
  }
}

class LogsController extends BaseController {
  LogsController({
    required LogsRepository logsRepository,
  }) : _logsRepository = logsRepository;

  final LogsRepository _logsRepository;

  List<SystemLog> logs = const <SystemLog>[];
  int? level;
  String query = '';

  @override
  bool get hasData => logs.isNotEmpty;

  Future<void> refresh({bool silent = false}) {
    return runLoad(() async {
      logs = await _logsRepository.listLogs(
        level: level,
        content: query,
      );
    }, silent: silent);
  }

  void setLevel(int? value) {
    level = value;
    safeNotify();
  }

  void setQuery(String value) {
    query = value;
    safeNotify();
  }
}

class StorageController extends BaseController {
  StorageController({
    required SettingsRepository settingsRepository,
    required RecoveryRepository recoveryRepository,
  })  : _settingsRepository = settingsRepository,
        _recoveryRepository = recoveryRepository;

  final SettingsRepository _settingsRepository;
  final RecoveryRepository _recoveryRepository;

  SystemSettings? settings;
  RecoveryOverview? recoveryOverview;

  @override
  bool get hasData => settings != null || recoveryOverview != null;

  Future<void> refresh({bool silent = false}) {
    return runLoad(() async {
      final results = await Future.wait<dynamic>(<Future<dynamic>>[
        _settingsRepository.getSettings(),
        _recoveryRepository.getOverview(),
      ]);
      settings = results[0] as SystemSettings;
      recoveryOverview = results[1] as RecoveryOverview;
    }, silent: silent);
  }

  Future<CleanupOperation> runRetentionCleanup() {
    return _settingsRepository.runRetentionCleanup();
  }
}

class MediaBrowserController extends BaseController {
  MediaBrowserController({
    required MediaRepository mediaRepository,
  }) : _mediaRepository = mediaRepository;

  final MediaRepository _mediaRepository;

  MediaBrowserResponse? response;
  String currentPath = '';

  @override
  bool get hasData => response != null;

  Future<void> refresh({bool silent = false, String? path}) {
    return runLoad(() async {
      currentPath = path ?? currentPath;
      response = await _mediaRepository.browse(path: currentPath);
    }, silent: silent);
  }

  Uri fileUri(String relativePath, {bool download = false}) {
    return _mediaRepository.buildFileUri(relativePath: relativePath, download: download);
  }

  Future<String> transcodeFile(String relativePath) {
    return _mediaRepository.transcodeFile(relativePath);
  }
}
