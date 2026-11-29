import 'dart:async';

import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_scope.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/widgets/app_empty_state.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/app_search_bar.dart';
import 'package:live_recorder_mobile/core/widgets/mobile_header.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/main_controllers.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/room_detail_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/widgets/room_card.dart';

class RoomsPage extends StatefulWidget {
  const RoomsPage({
    super.key,
    required this.controller,
    required this.userInitials,
    required this.onOpenLogs,
    required this.onOpenProfile,
  });

  final RoomsController controller;
  final String userInitials;
  final VoidCallback onOpenLogs;
  final VoidCallback onOpenProfile;

  @override
  State<RoomsPage> createState() => _RoomsPageState();
}

class _RoomsPageState extends State<RoomsPage> {
  late final TextEditingController _searchController = TextEditingController(
    text: widget.controller.query,
  );
  CancelToken? _activeToken;
  bool _submitting = false;

  @override
  void initState() {
    super.initState();
    if (!widget.controller.hasData) {
      widget.controller.refresh();
    }
  }

  @override
  void dispose() {
    _activeToken?.cancel();
    _searchController.dispose();
    super.dispose();
  }

  Future<void> _showAddRoomDialog() async {
    final TextEditingController controller = TextEditingController();
    await showDialog<void>(
      context: context,
      builder: (BuildContext context) {
        return AlertDialog(
          title: const Text('新增直播间'),
          content: TextField(
            controller: controller,
            decoration: const InputDecoration(labelText: '直播间链接 / Room ID'),
          ),
          actions: <Widget>[
            TextButton(
              onPressed: () => Navigator.of(context).pop(),
              child: const Text('取消'),
            ),
            FilledButton(
              onPressed: () async {
                Navigator.of(context).pop();
                if (controller.text.trim().isEmpty) {
                  return;
                }
                await _runAction(
                  (CancelToken token) => widget.controller.createRoom(
                    url: controller.text.trim(),
                    cancelToken: token,
                  ),
                );
              },
              child: const Text('添加'),
            ),
          ],
        );
      },
    );
    controller.dispose();
  }

  /// Cancellable submit helper: the token dies with the page and 超时 / 已取消
  /// are reported distinctly from real backend errors.
  Future<void> _runAction(
    Future<String> Function(CancelToken token) action,
  ) async {
    final ScaffoldMessengerState messenger = ScaffoldMessenger.of(context);
    final CancelToken token = CancelToken();

    _activeToken?.cancel();
    _activeToken = token;
    if (mounted) {
      setState(() {
        _submitting = true;
      });
    }

    try {
      final String message = await action(token);
      messenger.showSnackBar(SnackBar(content: Text(message)));
    } on ApiCancelledException {
      messenger.showSnackBar(const SnackBar(content: Text('操作已取消')));
    } catch (error) {
      messenger.showSnackBar(SnackBar(content: Text(apiErrorMessage(error))));
    } finally {
      if (identical(_activeToken, token)) {
        _activeToken = null;
        if (mounted) {
          setState(() {
            _submitting = false;
          });
        }
      }
    }
  }

  void _cancelSubmit() {
    _activeToken?.cancel();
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
                    await _runAction(
                      (CancelToken token) => widget.controller.startRecording(
                        room: room,
                        preferredQuality: qualityController.text.trim(),
                        outputFormat: outputFormat.value,
                        cancelToken: token,
                      ),
                    );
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
    final qualityController = TextEditingController(
      text:
          room.overrides.preferredQuality ??
          room.effectiveSettings.preferredQuality,
    );
    final segmentController = TextEditingController(
      text:
          (room.overrides.segmentDurationMinutes ??
                  room.effectiveSettings.segmentDurationMinutes)
              .toString(),
    );
    bool isPinned = room.isPinned;
    bool isPriority = room.isPriority;
    int outputFormat =
        room.overrides.outputFormat ?? room.effectiveSettings.outputFormat;
    int saveMode = room.overrides.saveMode ?? room.effectiveSettings.saveMode;
    int recordingTemplate =
        room.overrides.recordingTemplate ??
        room.effectiveSettings.recordingTemplate;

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
                        const SizedBox(height: 14),
                        SwitchListTile(
                          value: isPinned,
                          onChanged: (bool value) =>
                              setSheetState(() => isPinned = value),
                          title: const Text('置顶'),
                        ),
                        SwitchListTile(
                          value: isPriority,
                          onChanged: (bool value) =>
                              setSheetState(() => isPriority = value),
                          title: const Text('重点主播'),
                        ),
                        const Divider(height: 28),
                        const Text(
                          '录制设置',
                          style: TextStyle(
                            fontSize: 16,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: qualityController,
                          decoration: const InputDecoration(labelText: '默认清晰度'),
                        ),
                        const SizedBox(height: 14),
                        DropdownButtonFormField<int>(
                          initialValue: outputFormat,
                          decoration: const InputDecoration(
                            labelText: '默认输出格式',
                          ),
                          items: const <DropdownMenuItem<int>>[
                            DropdownMenuItem(value: 0, child: Text('MP4')),
                            DropdownMenuItem(value: 1, child: Text('TS')),
                          ],
                          onChanged: (int? value) => setSheetState(
                            () => outputFormat = value ?? outputFormat,
                          ),
                        ),
                        const SizedBox(height: 14),
                        DropdownButtonFormField<int>(
                          initialValue: saveMode,
                          decoration: const InputDecoration(labelText: '保存模式'),
                          items: const <DropdownMenuItem<int>>[
                            DropdownMenuItem(value: 0, child: Text('单文件')),
                            DropdownMenuItem(value: 1, child: Text('分段')),
                          ],
                          onChanged: (int? value) =>
                              setSheetState(() => saveMode = value ?? saveMode),
                        ),
                        const SizedBox(height: 14),
                        DropdownButtonFormField<int>(
                          initialValue: recordingTemplate,
                          decoration: const InputDecoration(labelText: '录制模板'),
                          items: const <DropdownMenuItem<int>>[
                            DropdownMenuItem(value: 0, child: Text('直接封装')),
                            DropdownMenuItem(value: 1, child: Text('均衡 MP4')),
                            DropdownMenuItem(value: 2, child: Text('归档 TS')),
                          ],
                          onChanged: (int? value) => setSheetState(
                            () =>
                                recordingTemplate = value ?? recordingTemplate,
                          ),
                        ),
                        const SizedBox(height: 14),
                        TextField(
                          controller: segmentController,
                          keyboardType: TextInputType.number,
                          decoration: const InputDecoration(
                            labelText: '分段时长（分钟）',
                          ),
                        ),
                        const SizedBox(height: 18),
                        SizedBox(
                          width: double.infinity,
                          child: FilledButton(
                            onPressed: () async {
                              Navigator.of(context).pop();
                              final pollingValue = int.tryParse(
                                pollingController.text.trim(),
                              );
                              final segmentValue = int.tryParse(
                                segmentController.text.trim(),
                              );
                              await _runAction(
                                (CancelToken token) =>
                                    widget.controller.saveMetadata(
                                      room: room,
                                      remark: remarkController.text,
                                      isPinned: isPinned,
                                      alias: aliasController.text,
                                      isPriority: isPriority,
                                      pollingIntervalSecondsOverride:
                                          pollingValue,
                                      cancelToken: token,
                                    ),
                              );
                              await _runAction(
                                (CancelToken token) =>
                                    widget.controller.saveRoomSettings(
                                      room: room,
                                      payload: <String, dynamic>{
                                        'preferredQualityOverride':
                                            qualityController.text.trim(),
                                        'outputFormatOverride': outputFormat,
                                        'saveModeOverride': saveMode,
                                        'recordingTemplateOverride':
                                            recordingTemplate,
                                        'segmentDurationMinutesOverride':
                                            segmentValue,
                                      },
                                      cancelToken: token,
                                    ),
                              );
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
    qualityController.dispose();
    segmentController.dispose();
  }

  PopupMenuButton<String> _roomMenu(LiveRoom room) {
    return PopupMenuButton<String>(
      onSelected: (String value) {
        switch (value) {
          case 'refresh':
            unawaited(
              _runAction(
                (CancelToken token) =>
                    widget.controller.refreshRoom(room, cancelToken: token),
              ),
            );
            return;
          case 'toggle':
            unawaited(
              _runAction(
                (CancelToken token) => widget.controller.toggleRoomEnabled(
                  room,
                  cancelToken: token,
                ),
              ),
            );
            return;
          case 'start':
            unawaited(_showStartRecordingSheet(room));
            return;
          case 'retry':
            unawaited(
              _runAction(
                (CancelToken token) =>
                    widget.controller.retryRoom(room, cancelToken: token),
              ),
            );
            return;
          case 'edit':
            unawaited(_showEditSheet(room));
            return;
        }
      },
      itemBuilder: (BuildContext context) => <PopupMenuEntry<String>>[
        const PopupMenuItem(value: 'refresh', child: Text('刷新状态')),
        PopupMenuItem(
          value: 'toggle',
          child: Text(room.isEnabled ? '停用' : '启用'),
        ),
        const PopupMenuItem(value: 'start', child: Text('开始录制')),
        const PopupMenuItem(value: 'retry', child: Text('重试恢复')),
        const PopupMenuItem(value: 'edit', child: Text('编辑')),
      ],
    );
  }

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: widget.controller,
      builder: (BuildContext context, _) {
        final filteredRooms = widget.controller.filteredRooms;
        return RefreshIndicator(
          onRefresh: () => widget.controller.refresh(),
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.only(bottom: 100),
            children: <Widget>[
              MobileHeader(
                eyebrow: '直播状态 · 录制状态',
                title: '直播间',
                userInitials: widget.userInitials,
                onNotificationsPressed: widget.onOpenLogs,
                onProfilePressed: widget.onOpenProfile,
              ),
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: 16),
                child: AppSearchBar(
                  controller: _searchController,
                  hintText: '搜索主播 / Room ID / 状态',
                  onChanged: widget.controller.setQuery,
                ),
              ),
              const SizedBox(height: 12),
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: 16),
                child: Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: RoomFilter.values
                      .map((RoomFilter filter) {
                        final label = switch (filter) {
                          RoomFilter.all => '全部',
                          RoomFilter.live => '直播中',
                          RoomFilter.recording => '录制中',
                          RoomFilter.error => '异常',
                          RoomFilter.retrying => '重试中',
                        };
                        return FilterChip(
                          selected: widget.controller.filter == filter,
                          onSelected: (_) =>
                              widget.controller.setFilter(filter),
                          label: Text(label),
                        );
                      })
                      .toList(growable: false),
                ),
              ),
              const SizedBox(height: 12),
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: 16),
                child: Row(
                  children: <Widget>[
                    FilledButton.tonalIcon(
                      onPressed: _showAddRoomDialog,
                      icon: const Icon(Icons.add_rounded),
                      label: const Text('新增直播间'),
                    ),
                    if (_submitting) ...<Widget>[
                      const SizedBox(width: 8),
                      TextButton.icon(
                        onPressed: _cancelSubmit,
                        icon: const Icon(Icons.close_rounded, size: 16),
                        label: const Text('取消'),
                      ),
                    ],
                  ],
                ),
              ),
              const SizedBox(height: 12),
              if (widget.controller.isLoading && !widget.controller.hasData)
                const Padding(
                  padding: EdgeInsets.symmetric(horizontal: 16),
                  child: SkeletonCard(height: 180),
                )
              else if (widget.controller.errorMessage != null &&
                  !widget.controller.hasData)
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 16),
                  child: AppErrorCard(
                    message: widget.controller.errorMessage!,
                    onRetry: () {
                      widget.controller.refresh();
                    },
                  ),
                )
              else if (filteredRooms.isEmpty)
                const Padding(
                  padding: EdgeInsets.symmetric(horizontal: 16),
                  child: AppEmptyState(),
                )
              else
                ...filteredRooms.map((LiveRoom room) {
                  return Padding(
                    padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
                    child: RoomCard(
                      room: room,
                      session: widget.controller.sessionForRoom(room.id),
                      recentEvent: widget.controller.recentEventForRoom(room),
                      trailing: _roomMenu(room),
                      onTap: () {
                        final dependencies = AppScope.of(context);
                        Navigator.of(context).push(
                          MaterialPageRoute<void>(
                            builder: (_) => RoomDetailPage(
                              dependencies: dependencies,
                              roomId: room.id,
                            ),
                          ),
                        );
                      },
                    ),
                  );
                }),
            ],
          ),
        );
      },
    );
  }
}
