import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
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
  }) : _liveRoomsRepository = liveRoomsRepository,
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

  Future<void> refresh({bool silent = false, CancelToken? cancelToken}) {
    return runLoad(
      () async {
        final options = requestOptions();
        final results = await Future.wait<dynamic>(<Future<dynamic>>[
          _liveRoomsRepository.getRoom(roomId, options: options),
          _recordingsRepository.listSessions(
            liveRoomId: roomId,
            options: options,
          ),
          _recoveryRepository.getOverview(options: options),
        ]);
        room = results[0] as LiveRoom;
        sessions = results[1] as List<RecordSession>;
        recoveryOverview = results[2] as RecoveryOverview;
      },
      silent: silent,
      cancelToken: cancelToken,
    );
  }

  RecoverableLiveRoom? get recoveryInfo {
    try {
      return recoveryOverview?.liveRooms.firstWhere(
        (RecoverableLiveRoom item) => item.liveRoomId == roomId,
      );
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
  }) : _recordingsRepository = recordingsRepository,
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

  Future<void> refresh({bool silent = false, CancelToken? cancelToken}) {
    return runLoad(
      () async {
        final options = requestOptions();
        final results = await Future.wait<dynamic>(<Future<dynamic>>[
          _recordingsRepository.getTaskDetail(taskId, options: options),
          _settingsRepository.getSettings(options: options),
        ]);
        detail = results[0] as RecordTaskDetail;
        settings = results[1] as SystemSettings;
      },
      silent: silent,
      cancelToken: cancelToken,
    );
  }

  Future<RecordPreviewTicket> createPreviewTicket({CancelToken? cancelToken}) {
    return _recordingsRepository.createPreviewTicket(
      taskId,
      options: ApiRequestOptions(cancelToken: cancelToken),
    );
  }

  /// Starts the upload as a cancellable background job.
  Future<OperationJob> uploadTask({CancelToken? cancelToken}) {
    return _recordingsRepository.uploadTask(
      taskId,
      options: ApiRequestOptions(cancelToken: cancelToken),
    );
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
    return _mediaRepository.buildFileUri(
      relativePath: relativePath,
      download: true,
    );
  }
}

class LogsController extends BaseController {
  LogsController({required LogsRepository logsRepository})
    : _logsRepository = logsRepository;

  final LogsRepository _logsRepository;

  List<SystemLog> logs = const <SystemLog>[];
  int? level;
  String query = '';

  @override
  bool get hasData => logs.isNotEmpty;

  Future<void> refresh({bool silent = false, CancelToken? cancelToken}) {
    return runLoad(
      () async {
        logs = await _logsRepository.listLogs(
          level: level,
          content: query,
          options: requestOptions(),
        );
      },
      silent: silent,
      cancelToken: cancelToken,
    );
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
  }) : _settingsRepository = settingsRepository,
       _recoveryRepository = recoveryRepository;

  final SettingsRepository _settingsRepository;
  final RecoveryRepository _recoveryRepository;

  SystemSettings? settings;
  RecoveryOverview? recoveryOverview;

  @override
  bool get hasData => settings != null || recoveryOverview != null;

  Future<void> refresh({bool silent = false, CancelToken? cancelToken}) {
    return runLoad(
      () async {
        final options = requestOptions();
        final results = await Future.wait<dynamic>(<Future<dynamic>>[
          _settingsRepository.getSettings(options: options),
          _recoveryRepository.getOverview(options: options),
        ]);
        settings = results[0] as SystemSettings;
        recoveryOverview = results[1] as RecoveryOverview;
      },
      silent: silent,
      cancelToken: cancelToken,
    );
  }

  /// Still synchronous: returns the queued [CleanupOperation].
  Future<CleanupOperation> runRetentionCleanup({CancelToken? cancelToken}) {
    return _settingsRepository.runRetentionCleanup(
      options: ApiRequestOptions(cancelToken: cancelToken),
    );
  }
}

class MediaBrowserController extends BaseController {
  MediaBrowserController({required MediaRepository mediaRepository})
    : _mediaRepository = mediaRepository;

  final MediaRepository _mediaRepository;

  MediaBrowserResponse? response;
  String currentPath = '';

  @override
  bool get hasData => response != null;

  /// Listing only: `/api/media/browser` no longer returns metadata and the
  /// request deliberately passes no metadata flag.
  Future<void> refresh({
    bool silent = false,
    String? path,
    CancelToken? cancelToken,
  }) {
    return runLoad(
      () async {
        currentPath = path ?? currentPath;
        response = await _mediaRepository.browse(
          path: currentPath,
          options: requestOptions(),
        );
      },
      silent: silent,
      cancelToken: cancelToken,
    );
  }

  Uri fileUri(String relativePath, {bool download = false}) {
    return _mediaRepository.buildFileUri(
      relativePath: relativePath,
      download: download,
    );
  }

  Future<MediaFileMetadata> loadMetadata(
    String relativePath, {
    CancelToken? cancelToken,
  }) {
    return _mediaRepository.getMetadata(
      relativePath,
      options: ApiRequestOptions(cancelToken: cancelToken),
    );
  }

  /// Submits the transcode job. The caller tracks the returned [OperationJob].
  Future<OperationJob> transcodeFile(
    String relativePath, {
    CancelToken? cancelToken,
  }) {
    return _mediaRepository.transcodeFile(
      relativePath,
      options: ApiRequestOptions(cancelToken: cancelToken),
    );
  }
}
