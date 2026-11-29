import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/polling/polling_controller.dart';
import 'package:live_recorder_mobile/core/utils/live_room_utils.dart';
import 'package:live_recorder_mobile/core/utils/path_utils.dart';
import 'package:live_recorder_mobile/core/utils/status_labels.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/live_rooms_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/media_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/recovery_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/recordings_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/settings_repository.dart';

enum RoomFilter { all, live, recording, error, retrying }

/// Base class for every screen controller.
///
/// A controller owns at most one in-flight load. That load can be aborted
/// (`cancelCurrent`), it always clears `isLoading` on cancel/timeout, and a
/// generation counter makes sure a superseded call cannot overwrite newer
/// state once it finally resolves.
abstract class BaseController extends ChangeNotifier {
  bool isLoading = false;
  String? errorMessage;
  bool _disposed = false;
  CancelToken? _activeToken;
  int _generation = 0;

  bool get hasData => false;

  /// Token of the load currently in flight, if any.
  CancelToken? get activeCancelToken => _activeToken;

  /// True while an in-flight request can still be aborted.
  bool get canCancel => _activeToken != null && !_activeToken!.isCancelled;

  /// Generation of the newest load. Capture it inside an action and hand it to
  /// [applyIfCurrent] to drop writes coming from a superseded call.
  @protected
  int get currentGeneration => _generation;

  @protected
  bool isCurrentGeneration(int generation) => generation == _generation;

  @protected
  bool applyIfCurrent(int generation, VoidCallback apply) {
    if (_disposed || generation != _generation) {
      return false;
    }
    apply();
    return true;
  }

  /// Options bound to the running load so repository calls abort together with
  /// [cancelCurrent] and [dispose].
  @protected
  ApiRequestOptions requestOptions({Duration? timeout}) {
    return ApiRequestOptions(timeout: timeout, cancelToken: _activeToken);
  }

  @protected
  void safeNotify() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  /// Aborts the in-flight load and clears the busy flag immediately, so the UI
  /// never stays stuck behind a hung request.
  void cancelCurrent() {
    final CancelToken? token = _activeToken;
    _activeToken = null;
    _generation += 1;
    token?.cancel();
    if (isLoading) {
      isLoading = false;
    }
    safeNotify();
  }

  @protected
  Future<void> runLoad(
    Future<void> Function() action, {
    bool silent = false,
    Duration? timeout,
    CancelToken? cancelToken,
  }) async {
    final int generation = ++_generation;
    final CancelToken token = cancelToken ?? CancelToken();
    _activeToken = token;

    if (!silent) {
      isLoading = true;
      errorMessage = null;
      safeNotify();
    }

    try {
      final Future<void> pending = action();
      if (timeout == null) {
        await pending;
      } else {
        await pending.timeout(timeout);
      }
      if (generation == _generation) {
        errorMessage = null;
      }
    } on ApiCancelledException {
      // Cancellation is not a failure: the previous error copy stays visible
      // and the busy flag is cleared in `finally`.
    } on ApiTimeoutException catch (error) {
      if (generation == _generation && (!silent || !hasData)) {
        errorMessage = error.message;
      }
    } on ApiException catch (error) {
      if (generation == _generation && (!silent || !hasData)) {
        errorMessage = error.message;
      }
    } on TimeoutException {
      if (generation == _generation && (!silent || !hasData)) {
        errorMessage = '请求超时，请稍后重试';
      }
    } catch (error) {
      if (generation == _generation && (!silent || !hasData)) {
        errorMessage = error.toString();
      }
    } finally {
      if (generation == _generation) {
        if (identical(_activeToken, token)) {
          _activeToken = null;
        }
        if (!silent) {
          isLoading = false;
        }
        safeNotify();
      }
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _generation += 1;
    final CancelToken? token = _activeToken;
    _activeToken = null;
    token?.cancel();
    isLoading = false;
    super.dispose();
  }
}

class DashboardController extends BaseController {
  DashboardController({
    required LiveRoomsRepository liveRoomsRepository,
    required RecordingsRepository recordingsRepository,
    required RecoveryRepository recoveryRepository,
  }) : _liveRoomsRepository = liveRoomsRepository,
       _recordingsRepository = recordingsRepository,
       _recoveryRepository = recoveryRepository {
    _polling = PollingController(
      interval: const Duration(seconds: 15),
      onTick: () => refresh(silent: true, cancelToken: _polling.currentToken),
    );
  }

  final LiveRoomsRepository _liveRoomsRepository;
  final RecordingsRepository _recordingsRepository;
  final RecoveryRepository _recoveryRepository;
  late final PollingController _polling;

  List<LiveRoom> rooms = const <LiveRoom>[];
  List<RecordSession> sessions = const <RecordSession>[];
  List<RecordTask> tasks = const <RecordTask>[];
  RecoveryOverview? recoveryOverview;

  @override
  bool get hasData =>
      rooms.isNotEmpty ||
      sessions.isNotEmpty ||
      tasks.isNotEmpty ||
      recoveryOverview != null;

  Future<void> refresh({bool silent = false, CancelToken? cancelToken}) {
    return runLoad(
      () async {
        final options = requestOptions();
        final results = await Future.wait<dynamic>(<Future<dynamic>>[
          _liveRoomsRepository.listRooms(options: options),
          _recordingsRepository.listSessions(options: options),
          _recordingsRepository.listTasks(options: options),
          _recoveryRepository.getOverview(options: options),
        ]);

        rooms = (results[0] as List<LiveRoom>)
          ..sort(
            (LiveRoom a, LiveRoom b) => b.updatedAt.compareTo(a.updatedAt),
          );
        sessions = results[1] as List<RecordSession>;
        tasks = (results[2] as List<RecordTask>)
          ..sort(
            (RecordTask a, RecordTask b) => b.createdAt.compareTo(a.createdAt),
          );
        recoveryOverview = results[3] as RecoveryOverview;
      },
      silent: silent,
      cancelToken: cancelToken,
    );
  }

  void setActive(bool active) {
    _polling.setActive(active);
  }

  void cancelInFlight() {
    _polling.cancelInFlight();
    cancelCurrent();
  }

  int get onlineRoomCount =>
      rooms.where((LiveRoom room) => room.availabilityStatus == 2).length;

  int get activeRecordingTaskCount =>
      tasks.where((RecordTask task) => isTaskActive(task.status)).length;

  int get todayRecordingCount {
    final now = DateTime.now();
    return tasks.where((RecordTask task) {
      final createdAt = DateTime.tryParse(task.createdAt)?.toLocal();
      return createdAt != null &&
          createdAt.year == now.year &&
          createdAt.month == now.month &&
          createdAt.day == now.day;
    }).length;
  }

  int get alertCount {
    final recoveryCount =
        (recoveryOverview?.liveRooms.length ?? 0) +
        (recoveryOverview?.finalizations.length ?? 0);
    final failedTasks = tasks
        .where((RecordTask task) => isTaskFailed(task.status))
        .length;
    return recoveryCount + failedTasks;
  }

  String get clusterHealthLabel {
    final storage = recoveryOverview?.storage;
    if (storage == null) {
      return '暂无集群数据';
    }
    if (!storage.isEnabled) {
      return '存储守护未启用';
    }
    if (storage.message.trim().isNotEmpty) {
      return storage.message;
    }
    return storage.hasEnoughSpace ? '存储空间正常' : '存储空间告警';
  }

  String get clusterNodeCountLabel => '--';

  String get concurrentRecordingLabel =>
      '${sessions.where((RecordSession session) => isTaskActive(session.status)).length}';

  String get storageUsageLabel {
    final storage = recoveryOverview?.storage;
    if (storage == null) {
      return '--';
    }
    return storage.message.trim().isEmpty ? '--' : storage.message;
  }

  List<int> get throughputBuckets {
    final now = DateTime.now();
    final buckets = List<int>.filled(8, 0);

    for (final RecordTask task in tasks) {
      final parsed = DateTime.tryParse(
        task.startedAt ?? task.createdAt,
      )?.toLocal();
      if (parsed == null) {
        continue;
      }

      final diff = now.difference(parsed);
      if (diff.inHours < 0 || diff.inHours >= 8) {
        continue;
      }

      final index = 7 - diff.inHours;
      buckets[index] += 1;
    }

    return buckets;
  }

  List<LiveRoom> get focusRooms {
    final prioritized = rooms
        .where((LiveRoom room) => room.isPinned || room.isPriority)
        .toList(growable: false);
    if (prioritized.isNotEmpty) {
      return prioritized.take(4).toList(growable: false);
    }
    return rooms.take(4).toList(growable: false);
  }

  RecordSession? activeSessionForRoom(String roomId) {
    try {
      return sessions.firstWhere(
        (RecordSession session) =>
            session.liveRoomId == roomId && isTaskActive(session.status),
      );
    } catch (_) {
      return null;
    }
  }

  @override
  void dispose() {
    _polling.dispose();
    super.dispose();
  }
}

class RoomsController extends BaseController {
  RoomsController({
    required LiveRoomsRepository liveRoomsRepository,
    required RecordingsRepository recordingsRepository,
    required RecoveryRepository recoveryRepository,
  }) : _liveRoomsRepository = liveRoomsRepository,
       _recordingsRepository = recordingsRepository,
       _recoveryRepository = recoveryRepository {
    _polling = PollingController(
      interval: const Duration(seconds: 15),
      onTick: () => refresh(silent: true, cancelToken: _polling.currentToken),
    );
  }

  final LiveRoomsRepository _liveRoomsRepository;
  final RecordingsRepository _recordingsRepository;
  final RecoveryRepository _recoveryRepository;
  late final PollingController _polling;

  List<LiveRoom> rooms = const <LiveRoom>[];
  List<RecordSession> sessions = const <RecordSession>[];
  RecoveryOverview? recoveryOverview;
  String query = '';
  RoomFilter filter = RoomFilter.all;
  String? busyRoomId;

  @override
  bool get hasData =>
      rooms.isNotEmpty || sessions.isNotEmpty || recoveryOverview != null;

  Future<void> refresh({bool silent = false, CancelToken? cancelToken}) {
    return runLoad(
      () async {
        final options = requestOptions();
        final results = await Future.wait<dynamic>(<Future<dynamic>>[
          _liveRoomsRepository.listRooms(options: options),
          _recordingsRepository.listSessions(options: options),
          _recoveryRepository.getOverview(options: options),
        ]);

        sessions = results[1] as List<RecordSession>;
        recoveryOverview = results[2] as RecoveryOverview;
        rooms = (results[0] as List<LiveRoom>)..sort(compareRooms);
      },
      silent: silent,
      cancelToken: cancelToken,
    );
  }

  @protected
  int compareRooms(LiveRoom a, LiveRoom b) {
    final priorityA = (a.isPinned || a.isPriority) ? 1 : 0;
    final priorityB = (b.isPinned || b.isPriority) ? 1 : 0;
    if (priorityA != priorityB) {
      return priorityB.compareTo(priorityA);
    }
    return b.updatedAt.compareTo(a.updatedAt);
  }

  void setActive(bool active) {
    _polling.setActive(active);
  }

  void cancelInFlight() {
    _polling.cancelInFlight();
    cancelCurrent();
  }

  void setQuery(String value) {
    query = value;
    safeNotify();
  }

  void setFilter(RoomFilter value) {
    filter = value;
    safeNotify();
  }

  List<LiveRoom> get filteredRooms {
    final normalizedQuery = query.trim().toLowerCase();
    return rooms
        .where((LiveRoom room) {
          if (normalizedQuery.isNotEmpty) {
            final searchPool = <String>[
              room.title ?? '',
              room.anchorName ?? '',
              room.roomId,
              room.platformName,
              room.alias ?? '',
              recentEventForRoom(room),
            ].join(' ').toLowerCase();
            if (!searchPool.contains(normalizedQuery)) {
              return false;
            }
          }

          switch (filter) {
            case RoomFilter.all:
              return true;
            case RoomFilter.live:
              return room.availabilityStatus == 2;
            case RoomFilter.recording:
              return room.currentRecordingState == 2;
            case RoomFilter.error:
              return roomHasError(room);
            case RoomFilter.retrying:
              return roomIsRetrying(room);
          }
        })
        .toList(growable: false);
  }

  RecordSession? sessionForRoom(String roomId) {
    final matchingSessions = sessions
        .where((RecordSession session) => session.liveRoomId == roomId)
        .toList(growable: false);
    if (matchingSessions.isEmpty) {
      return null;
    }
    matchingSessions.sort(
      (RecordSession a, RecordSession b) =>
          (b.startedAt ?? b.createdAt).compareTo(a.startedAt ?? a.createdAt),
    );
    return matchingSessions.first;
  }

  RecoverableLiveRoom? recoveryInfoForRoom(String roomId) {
    try {
      return recoveryOverview?.liveRooms.firstWhere(
        (RecoverableLiveRoom item) => item.liveRoomId == roomId,
      );
    } catch (_) {
      return null;
    }
  }

  String recentEventForRoom(LiveRoom room) {
    final recoveryInfo = recoveryInfoForRoom(room.id);
    return recoveryInfo?.lastAutoStartDecisionSummary ??
        room.lastAutoStartDecisionSummary ??
        autoStartDecisionLabel(
          recoveryInfo?.lastAutoStartDecisionCode ??
              room.lastAutoStartDecisionCode,
        );
  }

  bool roomHasError(LiveRoom room) {
    final code = (room.lastAutoStartDecisionCode ?? '').toLowerCase();
    return recoveryInfoForRoom(room.id) != null ||
        code.contains('fail') ||
        code.contains('error');
  }

  bool roomIsRetrying(LiveRoom room) {
    final code = (room.lastAutoStartDecisionCode ?? '').toLowerCase();
    return code.contains('retry');
  }

  Future<String> createRoom({
    required String url,
    int? platformOverride,
    CancelToken? cancelToken,
  }) async {
    await _liveRoomsRepository.createRoom(
      url: url,
      platformOverride: platformOverride,
      options: ApiRequestOptions(cancelToken: cancelToken),
    );
    await refresh(silent: true);
    return '直播间已添加';
  }

  Future<String> toggleRoomEnabled(
    LiveRoom room, {
    CancelToken? cancelToken,
  }) async {
    busyRoomId = room.id;
    safeNotify();
    try {
      await _liveRoomsRepository.setRoomEnabled(
        roomId: room.id,
        isEnabled: !room.isEnabled,
        options: ApiRequestOptions(cancelToken: cancelToken),
      );
      await refresh(silent: true);
      return room.isEnabled ? '直播间已停用' : '直播间已启用';
    } finally {
      busyRoomId = null;
      safeNotify();
    }
  }

  Future<String> refreshRoom(LiveRoom room, {CancelToken? cancelToken}) async {
    busyRoomId = room.id;
    safeNotify();
    try {
      await _liveRoomsRepository.refreshRoom(
        room.id,
        options: ApiRequestOptions(cancelToken: cancelToken),
      );
      await refresh(silent: true);
      return '直播状态已刷新';
    } finally {
      busyRoomId = null;
      safeNotify();
    }
  }

  Future<String> startRecording({
    required LiveRoom room,
    String? preferredQuality,
    int? outputFormat,
    CancelToken? cancelToken,
  }) async {
    busyRoomId = room.id;
    safeNotify();
    try {
      await _recordingsRepository.startRecording(
        liveRoomId: room.id,
        preferredQuality:
            preferredQuality ?? room.effectiveSettings.preferredQuality,
        outputFormat: outputFormat ?? room.effectiveSettings.outputFormat,
        options: ApiRequestOptions(cancelToken: cancelToken),
      );
      await refresh(silent: true);
      return '录制任务已启动';
    } finally {
      busyRoomId = null;
      safeNotify();
    }
  }

  Future<String> retryRoom(LiveRoom room, {CancelToken? cancelToken}) async {
    busyRoomId = room.id;
    safeNotify();
    try {
      await _recoveryRepository.retryLiveRoom(
        room.id,
        options: ApiRequestOptions(cancelToken: cancelToken),
      );
      await refresh(silent: true);
      return '已提交重试请求';
    } finally {
      busyRoomId = null;
      safeNotify();
    }
  }

  Future<String> saveMetadata({
    required LiveRoom room,
    required String? remark,
    required bool isPinned,
    required String? alias,
    required bool isPriority,
    required int? pollingIntervalSecondsOverride,
    CancelToken? cancelToken,
  }) async {
    busyRoomId = room.id;
    safeNotify();
    try {
      await _liveRoomsRepository.updateMetadata(
        roomId: room.id,
        payload: <String, dynamic>{
          'remark': remark?.trim().isEmpty ?? true ? null : remark?.trim(),
          'isPinned': isPinned,
          'alias': alias?.trim().isEmpty ?? true ? null : alias?.trim(),
          'isPriority': isPriority,
          'pollingIntervalSecondsOverride': pollingIntervalSecondsOverride,
        },
        options: ApiRequestOptions(cancelToken: cancelToken),
      );
      await refresh(silent: true);
      return '房间信息已保存';
    } finally {
      busyRoomId = null;
      safeNotify();
    }
  }

  Future<String> saveRoomSettings({
    required LiveRoom room,
    required Map<String, dynamic> payload,
    CancelToken? cancelToken,
  }) async {
    busyRoomId = room.id;
    safeNotify();
    try {
      await _liveRoomsRepository.updateSettings(
        roomId: room.id,
        payload: payload,
        options: ApiRequestOptions(cancelToken: cancelToken),
      );
      await refresh(silent: true);
      return '录制设置已保存';
    } finally {
      busyRoomId = null;
      safeNotify();
    }
  }

  @override
  void dispose() {
    _polling.dispose();
    super.dispose();
  }
}

class MonitorController extends RoomsController {
  MonitorController({
    required super.liveRoomsRepository,
    required super.recordingsRepository,
    required super.recoveryRepository,
  });

  @override
  int compareRooms(LiveRoom a, LiveRoom b) => compareMonitorRooms(a, b);
}

class RecordingsController extends BaseController {
  RecordingsController({
    required RecordingsRepository recordingsRepository,
    required SettingsRepository settingsRepository,
    required MediaRepository mediaRepository,
  }) : _recordingsRepository = recordingsRepository,
       _settingsRepository = settingsRepository,
       _mediaRepository = mediaRepository {
    _polling = PollingController(
      interval: const Duration(seconds: 15),
      onTick: () => refresh(silent: true, cancelToken: _polling.currentToken),
    );
  }

  final RecordingsRepository _recordingsRepository;
  final SettingsRepository _settingsRepository;
  final MediaRepository _mediaRepository;
  late final PollingController _polling;

  List<RecordTask> tasks = const <RecordTask>[];
  SystemSettings? settings;
  final Map<String, RecordTaskDetail> detailCache =
      <String, RecordTaskDetail>{};
  String query = '';

  @override
  bool get hasData => tasks.isNotEmpty || settings != null;

  Future<void> refresh({bool silent = false, CancelToken? cancelToken}) {
    return runLoad(
      () async {
        final options = requestOptions();
        final results = await Future.wait<dynamic>(<Future<dynamic>>[
          _recordingsRepository.listTasks(options: options),
          _settingsRepository.getSettings(options: options),
        ]);
        tasks = (results[0] as List<RecordTask>)
          ..sort(
            (RecordTask a, RecordTask b) => b.createdAt.compareTo(a.createdAt),
          );
        settings = results[1] as SystemSettings;
      },
      silent: silent,
      cancelToken: cancelToken,
    );
  }

  void setActive(bool active) {
    _polling.setActive(active);
  }

  void cancelInFlight() {
    _polling.cancelInFlight();
    cancelCurrent();
  }

  void setQuery(String value) {
    query = value;
    safeNotify();
  }

  List<RecordTask> get filteredTasks {
    final normalizedQuery = query.trim().toLowerCase();
    if (normalizedQuery.isEmpty) {
      return tasks;
    }

    return tasks
        .where((RecordTask task) {
          final searchPool = <String>[
            task.liveRoomTitle,
            task.roomId,
            task.outputFilePath ?? '',
          ].join(' ').toLowerCase();
          return searchPool.contains(normalizedQuery);
        })
        .toList(growable: false);
  }

  RecordTaskDetail? cachedDetail(String taskId) => detailCache[taskId];

  Future<void> ensureDetailLoaded(String taskId) async {
    if (detailCache.containsKey(taskId)) {
      return;
    }

    try {
      final detail = await _recordingsRepository.getTaskDetail(
        taskId,
        options: requestOptions(),
      );
      detailCache[taskId] = detail;
      safeNotify();
    } catch (_) {
      // Keep lightweight list rendering resilient.
    }
  }

  Uri? downloadUriForTask(RecordTask task) {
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

  @override
  void dispose() {
    _polling.dispose();
    super.dispose();
  }
}

class ProfileController extends BaseController {
  ProfileController({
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

  Future<SystemSettings> saveNotificationSettings(
    SystemSettings updated, {
    CancelToken? cancelToken,
  }) async {
    final saved = await _settingsRepository.updateSettings(
      updated,
      options: ApiRequestOptions(cancelToken: cancelToken),
    );
    settings = saved;
    safeNotify();
    return saved;
  }

  Future<CleanupOperation> runRetentionCleanup({CancelToken? cancelToken}) {
    return _settingsRepository.runRetentionCleanup(
      options: ApiRequestOptions(cancelToken: cancelToken),
    );
  }
}
