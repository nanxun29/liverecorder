import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_dependencies.dart';
import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/utils/formatters.dart';
import 'package:live_recorder_mobile/core/utils/live_room_utils.dart';
import 'package:live_recorder_mobile/core/utils/status_labels.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';
import 'package:live_recorder_mobile/core/widgets/app_empty_state.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/async_action_button.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/core/widgets/status_badge.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/detail_controllers.dart';
import 'package:url_launcher/url_launcher.dart';

class RoomDetailPage extends StatefulWidget {
  const RoomDetailPage({
    super.key,
    required this.dependencies,
    required this.roomId,
  });

  final AppDependencies dependencies;
  final String roomId;

  @override
  State<RoomDetailPage> createState() => _RoomDetailPageState();
}

class _RoomDetailPageState extends State<RoomDetailPage> {
  static const String _actionRefresh = 'refresh';
  static const String _actionStart = 'start';
  static const String _actionStop = 'stop';
  static const String _actionRetry = 'retry';
  static const String _actionSave = 'save';

  late final RoomDetailController _controller = RoomDetailController(
    liveRoomsRepository: widget.dependencies.liveRoomsRepository,
    recordingsRepository: widget.dependencies.recordingsRepository,
    recoveryRepository: widget.dependencies.recoveryRepository,
    roomId: widget.roomId,
  );

  /// Per-action busy state: one slow action must never disable the whole bar.
  final Set<String> _busyActions = <String>{};
  final Map<String, CancelToken> _actionTokens = <String, CancelToken>{};

  @override
  void initState() {
    super.initState();
    _controller.refresh();
  }

  @override
  void dispose() {
    for (final CancelToken token in _actionTokens.values) {
      token.cancel();
    }
    _actionTokens.clear();
    _controller.dispose();
    super.dispose();
  }

  bool _isBusy(String action) => _busyActions.contains(action);

  void _cancelAction(String action) {
    final CancelToken? token = _actionTokens.remove(action);
    token?.cancel();
    if (mounted) {
      setState(() {
        _busyActions.remove(action);
      });
    }
  }

  RecordSession? get _activeSession {
    final sessions = _controller.sessions
        .where((RecordSession session) => isTaskActive(session.status))
        .toList(growable: false);
    if (sessions.isEmpty) {
      return null;
    }
    sessions.sort(
      (RecordSession a, RecordSession b) =>
          (b.startedAt ?? b.createdAt).compareTo(a.startedAt ?? a.createdAt),
    );
    return sessions.first;
  }

  Future<void> _runAction(
    String action,
    Future<String> Function(CancelToken token) body,
  ) async {
    final ScaffoldMessengerState messenger = ScaffoldMessenger.of(context);
    final CancelToken token = CancelToken();

    _actionTokens[action]?.cancel();
    _actionTokens[action] = token;
    if (mounted) {
      setState(() {
        _busyActions.add(action);
      });
    }

    try {
      final String message = await body(token);
      if (!mounted) {
        return;
      }
      messenger.showSnackBar(SnackBar(content: Text(message)));
      await _controller.refresh(silent: true);
    } on ApiCancelledException {
      messenger.showSnackBar(const SnackBar(content: Text('操作已取消')));
    } catch (error) {
      messenger.showSnackBar(SnackBar(content: Text(apiErrorMessage(error))));
    } finally {
      if (identical(_actionTokens[action], token)) {
        _actionTokens.remove(action);
        if (mounted) {
          setState(() {
            _busyActions.remove(action);
          });
        }
      }
    }
  }

  Future<void> _openLiveRoom(LiveRoom room) async {
    final uri = resolveLiveRoomWatchUri(room);
    if (uri == null) {
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(const SnackBar(content: Text('当前直播间暂无可打开的真实链接')));
      return;
    }

    try {
      final launched = await launchUrl(uri, mode: LaunchMode.inAppBrowserView);
      if (!launched && mounted) {
        ScaffoldMessenger.of(
          context,
        ).showSnackBar(const SnackBar(content: Text('当前直播间暂无可打开的真实链接')));
      }
    } catch (_) {
      if (!mounted) {
        return;
      }
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(const SnackBar(content: Text('当前直播间暂无可打开的真实链接')));
    }
  }

  Future<void> _showStartRecordingSheet(LiveRoom room) async {
    final qualityController = TextEditingController(
      text: room.effectiveSettings.preferredQuality,
    );
    final outputFormat = ValueNotifier<int>(
      room.effectiveSettings.outputFormat,
    );

    await showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      showDragHandle: true,
      builder: (BuildContext context) {
        return Padding(
          padding: EdgeInsets.only(
            left: 20,
            right: 20,
            top: 8,
            bottom: MediaQuery.of(context).viewInsets.bottom + 20,
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: <Widget>[
              const Text(
                '开始录制',
                style: TextStyle(fontSize: 20, fontWeight: FontWeight.w800),
              ),
              const SizedBox(height: 16),
              TextField(
                controller: qualityController,
                decoration: const InputDecoration(labelText: '清晰度'),
              ),
              const SizedBox(height: 14),
              ValueListenableBuilder<int>(
                valueListenable: outputFormat,
                builder: (BuildContext context, int value, _) {
                  return DropdownButtonFormField<int>(
                    initialValue: value,
                    decoration: const InputDecoration(labelText: '输出格式'),
                    items: const <DropdownMenuItem<int>>[
                      DropdownMenuItem(value: 0, child: Text('MP4')),
                      DropdownMenuItem(value: 1, child: Text('TS')),
                    ],
                    onChanged: (int? next) {
                      if (next != null) {
                        outputFormat.value = next;
                      }
                    },
                  );
                },
              ),
              const SizedBox(height: 16),
              SizedBox(
                width: double.infinity,
                child: FilledButton(
                  onPressed: () async {
                    Navigator.of(context).pop();
                    await _runAction(_actionStart, (CancelToken token) async {
                      await widget.dependencies.recordingsRepository
                          .startRecording(
                            liveRoomId: room.id,
                            preferredQuality:
                                qualityController.text.trim().isEmpty
                                ? room.effectiveSettings.preferredQuality
                                : qualityController.text.trim(),
                            outputFormat: outputFormat.value,
                            options: ApiRequestOptions(cancelToken: token),
                          );
                      return '录制任务已启动';
                    });
                  },
                  child: const Text('启动录制'),
                ),
              ),
            ],
          ),
        );
      },
    );

    qualityController.dispose();
    outputFormat.dispose();
  }

  Future<void> _showEditSheet(LiveRoom room) async {
    final remarkController = TextEditingController(text: room.remark ?? '');
    final aliasController = TextEditingController(text: room.alias ?? '');
    final pollingController = TextEditingController(
      text: room.pollingIntervalSecondsOverride?.toString() ?? '',
    );
    bool isPinned = room.isPinned;
    bool isPriority = room.isPriority;

    await showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      showDragHandle: true,
      builder: (BuildContext context) {
        return StatefulBuilder(
          builder:
              (
                BuildContext context,
                void Function(void Function()) setSheetState,
              ) {
                return Padding(
                  padding: EdgeInsets.only(
                    left: 20,
                    right: 20,
                    top: 8,
                    bottom: MediaQuery.of(context).viewInsets.bottom + 20,
                  ),
                  child: SingleChildScrollView(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        const Text(
                          '编辑直播间',
                          style: TextStyle(
                            fontSize: 20,
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        const SizedBox(height: 16),
                        TextField(
                          controller: remarkController,
                          decoration: const InputDecoration(labelText: '备注'),
                        ),
                        const SizedBox(height: 14),
                        TextField(
                          controller: aliasController,
                          decoration: const InputDecoration(labelText: '主播别名'),
                        ),
                        const SizedBox(height: 14),
                        TextField(
                          controller: pollingController,
                          keyboardType: TextInputType.number,
                          decoration: const InputDecoration(
                            labelText: '单房间轮询间隔（秒）',
                          ),
                        ),
                        const SizedBox(height: 8),
                        SwitchListTile(
                          contentPadding: EdgeInsets.zero,
                          value: isPinned,
                          onChanged: (bool value) =>
                              setSheetState(() => isPinned = value),
                          title: const Text('置顶'),
                        ),
                        SwitchListTile(
                          contentPadding: EdgeInsets.zero,
                          value: isPriority,
                          onChanged: (bool value) =>
                              setSheetState(() => isPriority = value),
                          title: const Text('重点主播'),
                        ),
                        const SizedBox(height: 16),
                        SizedBox(
                          width: double.infinity,
                          child: FilledButton(
                            onPressed: () async {
                              Navigator.of(context).pop();
                              await _runAction(_actionSave, (
                                CancelToken token,
                              ) async {
                                await widget.dependencies.liveRoomsRepository
                                    .updateMetadata(
                                      roomId: room.id,
                                      payload: <String, dynamic>{
                                        'remark':
                                            remarkController.text.trim().isEmpty
                                            ? null
                                            : remarkController.text.trim(),
                                        'isPinned': isPinned,
                                        'alias':
                                            aliasController.text.trim().isEmpty
                                            ? null
                                            : aliasController.text.trim(),
                                        'isPriority': isPriority,
                                        'pollingIntervalSecondsOverride':
                                            int.tryParse(
                                              pollingController.text.trim(),
                                            ),
                                      },
                                      options: ApiRequestOptions(
                                        cancelToken: token,
                                      ),
                                    );
                                return '房间信息已保存';
                              });
                            },
                            child: const Text('保存'),
                          ),
                        ),
                      ],
                    ),
                  ),
                );
              },
        );
      },
    );

    remarkController.dispose();
    aliasController.dispose();
    pollingController.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('直播间详情')),
      body: ListenableBuilder(
        listenable: _controller,
        builder: (BuildContext context, _) {
          final activeSession = _activeSession;
          final room = _controller.room;
          final recoveryInfo = _controller.recoveryInfo;
          final allTasks = _controller.sessions
              .expand((RecordSession session) => session.tasks)
              .toList(growable: false);

          return RefreshIndicator(
            onRefresh: () => _controller.refresh(),
            child: ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.all(16),
              children: <Widget>[
                if (_controller.isLoading && !_controller.hasData)
                  const SkeletonCard(height: 260)
                else if (_controller.errorMessage != null &&
                    !_controller.hasData)
                  AppErrorCard(
                    message: _controller.errorMessage!,
                    onRetry: () {
                      _controller.refresh();
                    },
                  )
                else if (room == null)
                  const AppEmptyState(
                    title: '暂无直播间详情',
                    description: '当前房间没有返回可展示的真实详情。',
                  )
                else ...<Widget>[
                  _RoomHero(room: room),
                  const SizedBox(height: 12),
                  AppCard(
                    child: Wrap(
                      spacing: 12,
                      runSpacing: 12,
                      children: <Widget>[
                        if (hasLiveRoomWatchSource(room))
                          FilledButton.icon(
                            onPressed: () => _openLiveRoom(room),
                            icon: const Icon(Icons.play_circle_fill_rounded),
                            label: const Text('观看直播'),
                          ),
                        AsyncActionButton(
                          label: '刷新',
                          busyLabel: '刷新中',
                          icon: Icons.refresh_rounded,
                          tonal: true,
                          isBusy: _isBusy(_actionRefresh),
                          onCancel: () => _cancelAction(_actionRefresh),
                          onPressed: () => _runAction(_actionRefresh, (
                            CancelToken token,
                          ) async {
                            await widget.dependencies.liveRoomsRepository
                                .refreshRoom(
                                  room.id,
                                  options: ApiRequestOptions(
                                    cancelToken: token,
                                  ),
                                );
                            return '直播状态已刷新';
                          }),
                        ),
                        FilledButton.tonalIcon(
                          onPressed: () => _showStartRecordingSheet(room),
                          icon: const Icon(Icons.fiber_manual_record_rounded),
                          label: const Text('开始录制'),
                        ),
                        if (activeSession != null)
                          AsyncActionButton(
                            label: '停止录制',
                            busyLabel: '停止中',
                            icon: Icons.stop_circle_outlined,
                            tonal: true,
                            isBusy: _isBusy(_actionStop),
                            onCancel: () => _cancelAction(_actionStop),
                            onPressed: () => _runAction(_actionStop, (
                              CancelToken token,
                            ) async {
                              await widget.dependencies.recordingsRepository
                                  .stopSession(
                                    activeSession.id,
                                    options: ApiRequestOptions(
                                      cancelToken: token,
                                    ),
                                  );
                              return '停止录制请求已提交';
                            }),
                          ),
                        if (recoveryInfo != null ||
                            (room.lastAutoStartDecisionCode ?? '').isNotEmpty)
                          AsyncActionButton(
                            label: '重试',
                            busyLabel: '重试中',
                            icon: Icons.restart_alt_rounded,
                            tonal: true,
                            isBusy: _isBusy(_actionRetry),
                            onCancel: () => _cancelAction(_actionRetry),
                            onPressed: () => _runAction(_actionRetry, (
                              CancelToken token,
                            ) async {
                              await widget.dependencies.recoveryRepository
                                  .retryLiveRoom(
                                    room.id,
                                    options: ApiRequestOptions(
                                      cancelToken: token,
                                    ),
                                  );
                              return '重试请求已提交';
                            }),
                          ),
                        FilledButton.tonalIcon(
                          onPressed: () => _showEditSheet(room),
                          icon: const Icon(Icons.edit_outlined),
                          label: const Text('编辑'),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 12),
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        const Text(
                          '状态信息',
                          style: TextStyle(
                            color: Color(0xFF0F172A),
                            fontSize: 18,
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        const SizedBox(height: 16),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: <Widget>[
                            StatusBadge(
                              status: room.availabilityStatus,
                              context: 'availability',
                              label: availabilityLabel(room.availabilityStatus),
                            ),
                            StatusBadge(
                              status: room.currentRecordingState,
                              context: 'recording',
                              label: recordingStateLabel(
                                room.currentRecordingState,
                              ),
                            ),
                            if (room.isPinned)
                              const StatusBadge(
                                status: 'completed',
                                label: '置顶',
                              ),
                            if (room.isPriority)
                              const StatusBadge(
                                status: 'retrying',
                                label: '重点',
                              ),
                          ],
                        ),
                        const SizedBox(height: 16),
                        _DetailRow(
                          label: '平台',
                          value: room.platformName.isEmpty
                              ? '--'
                              : room.platformName,
                        ),
                        _DetailRow(
                          label: 'Room ID',
                          value: room.roomId.isEmpty ? '--' : room.roomId,
                        ),
                        _DetailRow(label: '在线人数', value: '--'),
                        _DetailRow(label: '码率', value: '--'),
                        _DetailRow(
                          label: '录制时长',
                          value: () {
                            if (activeSession == null) {
                              return '--';
                            }
                            final startedAt = DateTime.tryParse(
                              activeSession.startedAt ??
                                  activeSession.createdAt,
                            )?.toLocal();
                            if (startedAt == null) {
                              return '--';
                            }
                            return formatDurationSeconds(
                              DateTime.now().difference(startedAt).inSeconds,
                            );
                          }(),
                        ),
                        _DetailRow(label: '采集账号', value: '--'),
                        _DetailRow(
                          label: '最近事件',
                          value:
                              recoveryInfo?.lastAutoStartDecisionSummary ??
                              room.lastAutoStartDecisionSummary ??
                              autoStartDecisionLabel(
                                recoveryInfo?.lastAutoStartDecisionCode ??
                                    room.lastAutoStartDecisionCode,
                              ),
                        ),
                        _DetailRow(
                          label: '最近检查',
                          value: formatDateTime(room.lastCheckedAt),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 12),
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        const Text(
                          '录制策略',
                          style: TextStyle(
                            color: Color(0xFF0F172A),
                            fontSize: 18,
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        const SizedBox(height: 16),
                        _DetailRow(
                          label: '清晰度',
                          value: qualityLabel(
                            room.effectiveSettings.preferredQuality,
                          ),
                        ),
                        _DetailRow(
                          label: '输出格式',
                          value: outputFormatLabel(
                            room.effectiveSettings.outputFormat,
                          ),
                        ),
                        _DetailRow(
                          label: '保存模式',
                          value: saveModeLabel(room.effectiveSettings.saveMode),
                        ),
                        _DetailRow(
                          label: '录制模板',
                          value: recordingTemplateLabel(
                            room.effectiveSettings.recordingTemplate,
                          ),
                        ),
                        _DetailRow(
                          label: '分段时长',
                          value:
                              '${room.effectiveSettings.segmentDurationMinutes} 分钟',
                        ),
                        _DetailRow(
                          label: '自动重连',
                          value: room.effectiveSettings.enableAutoReconnect
                              ? '开启'
                              : '关闭',
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 12),
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        const Text(
                          '最近会话与文件',
                          style: TextStyle(
                            color: Color(0xFF0F172A),
                            fontSize: 18,
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        const SizedBox(height: 16),
                        if (_controller.sessions.isEmpty)
                          const AppEmptyState(
                            title: '暂无会话',
                            description: '当前直播间还没有可展示的录制会话。',
                          )
                        else ...<Widget>[
                          ..._controller.sessions.take(3).map((
                            RecordSession session,
                          ) {
                            return Padding(
                              padding: const EdgeInsets.only(bottom: 10),
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: <Widget>[
                                  Row(
                                    children: <Widget>[
                                      Expanded(
                                        child: Text(
                                          '会话 ${session.id}',
                                          style: const TextStyle(
                                            color: Color(0xFF0F172A),
                                            fontWeight: FontWeight.w700,
                                          ),
                                        ),
                                      ),
                                      StatusBadge(
                                        status: session.status,
                                        context: 'session',
                                        label: taskStatusLabel(session.status),
                                      ),
                                    ],
                                  ),
                                  const SizedBox(height: 6),
                                  Text(
                                    '${formatDateTime(session.startedAt ?? session.createdAt)} · 片段 ${session.segmentCount}',
                                    style: const TextStyle(
                                      color: Color(0xFF64748B),
                                    ),
                                  ),
                                  const Divider(height: 18),
                                ],
                              ),
                            );
                          }),
                          if (allTasks.isNotEmpty)
                            ...allTasks.take(5).map((RecordTask task) {
                              return Padding(
                                padding: const EdgeInsets.only(bottom: 8),
                                child: _TaskRow(task: task),
                              );
                            }),
                        ],
                      ],
                    ),
                  ),
                ],
              ],
            ),
          );
        },
      ),
    );
  }
}

class _RoomHero extends StatelessWidget {
  const _RoomHero({required this.room});

  final LiveRoom room;

  @override
  Widget build(BuildContext context) {
    final preview = room.coverUrl;
    return Card(
      margin: EdgeInsets.zero,
      clipBehavior: Clip.antiAlias,
      child: AspectRatio(
        aspectRatio: 16 / 9,
        child: Stack(
          fit: StackFit.expand,
          children: <Widget>[
            if (preview != null && preview.isNotEmpty)
              Image.network(
                preview,
                fit: BoxFit.cover,
                errorBuilder:
                    (
                      BuildContext context,
                      Object error,
                      StackTrace? stackTrace,
                    ) => const _FallbackHero(),
              )
            else
              const _FallbackHero(),
            Container(
              decoration: BoxDecoration(
                gradient: LinearGradient(
                  begin: Alignment.topCenter,
                  end: Alignment.bottomCenter,
                  colors: <Color>[
                    Colors.black.withValues(alpha: 0.15),
                    Colors.black.withValues(alpha: 0.60),
                  ],
                ),
              ),
            ),
            Positioned(
              left: 16,
              top: 16,
              child: StatusBadge(
                status: room.availabilityStatus,
                context: 'availability',
                label: availabilityLabel(room.availabilityStatus),
              ),
            ),
            Positioned(
              left: 16,
              right: 16,
              bottom: 16,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: <Widget>[
                  Text(
                    room.title ?? room.anchorName ?? room.roomId,
                    style: const TextStyle(
                      color: Colors.white,
                      fontSize: 22,
                      fontWeight: FontWeight.w800,
                    ),
                  ),
                  const SizedBox(height: 6),
                  Text(
                    '${room.platformName.isEmpty ? '--' : room.platformName} · Room ${room.roomId.isEmpty ? '--' : room.roomId}',
                    style: const TextStyle(color: Colors.white70),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _FallbackHero extends StatelessWidget {
  const _FallbackHero();

  @override
  Widget build(BuildContext context) {
    return const DecoratedBox(
      decoration: BoxDecoration(
        gradient: LinearGradient(
          colors: <Color>[Color(0xFF0F172A), Color(0xFF1E293B)],
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
        ),
      ),
      child: Center(
        child: Text(
          'LiveRecorder',
          style: TextStyle(
            color: Colors.white70,
            fontWeight: FontWeight.w700,
            letterSpacing: 1.2,
          ),
        ),
      ),
    );
  }
}

class _DetailRow extends StatelessWidget {
  const _DetailRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.only(bottom: 10),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          SizedBox(
            width: 96,
            child: Text(
              label,
              style: const TextStyle(
                color: Color(0xFF64748B),
                fontWeight: FontWeight.w600,
              ),
            ),
          ),
          Expanded(
            child: Text(
              value,
              style: const TextStyle(
                color: Color(0xFF0F172A),
                fontWeight: FontWeight.w700,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _TaskRow extends StatelessWidget {
  const _TaskRow({required this.task});

  final RecordTask task;

  @override
  Widget build(BuildContext context) {
    final fileName = (task.outputFilePath ?? '').split(RegExp(r'[\\/]')).last;
    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: const Color(0xFFF8FAFC),
        borderRadius: BorderRadius.circular(14),
      ),
      child: Row(
        children: <Widget>[
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: <Widget>[
                Text(
                  fileName.isEmpty ? '--' : fileName,
                  style: const TextStyle(
                    color: Color(0xFF0F172A),
                    fontWeight: FontWeight.w700,
                  ),
                ),
                const SizedBox(height: 4),
                Text(
                  '${formatDateTime(task.createdAt)} · ${formatDurationSeconds(task.durationSeconds)}',
                  style: const TextStyle(color: Color(0xFF64748B)),
                ),
              ],
            ),
          ),
          StatusBadge(
            status: task.status,
            context: 'task',
            label: taskStatusLabel(task.status),
          ),
        ],
      ),
    );
  }
}
