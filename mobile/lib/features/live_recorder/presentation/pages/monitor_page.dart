import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_scope.dart';
import 'package:live_recorder_mobile/core/utils/live_room_utils.dart';
import 'package:live_recorder_mobile/core/widgets/app_empty_state.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/mobile_header.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/main_controllers.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/room_detail_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/widgets/room_preview_card.dart';
import 'package:url_launcher/url_launcher.dart';

class MonitorPage extends StatefulWidget {
  const MonitorPage({
    super.key,
    required this.controller,
    required this.userInitials,
    required this.onOpenLogs,
    required this.onOpenProfile,
  });

  final MonitorController controller;
  final String userInitials;
  final VoidCallback onOpenLogs;
  final VoidCallback onOpenProfile;

  @override
  State<MonitorPage> createState() => _MonitorPageState();
}

class _MonitorPageState extends State<MonitorPage> {
  bool _paused = false;

  @override
  void initState() {
    super.initState();
    if (!widget.controller.hasData) {
      widget.controller.refresh();
    }
  }

  Future<void> _showAddRoomDialog() async {
    final TextEditingController controller = TextEditingController();
    await showDialog<void>(
      context: context,
      builder: (BuildContext context) {
        return AlertDialog(
          title: const Text('添加监控'),
          content: TextField(
            controller: controller,
            decoration: const InputDecoration(
              labelText: '直播间链接 / Room ID',
            ),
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
                final messenger = ScaffoldMessenger.of(this.context);
                try {
                  final message = await widget.controller.createRoom(
                    url: controller.text.trim(),
                  );
                  messenger.showSnackBar(SnackBar(content: Text(message)));
                } catch (error) {
                  messenger.showSnackBar(
                    SnackBar(content: Text(error.toString())),
                  );
                }
              },
              child: const Text('添加'),
            ),
          ],
        );
      },
    );
    controller.dispose();
  }

  Future<void> _openLiveRoom(LiveRoom room) async {
    final messenger = ScaffoldMessenger.of(context);
    final uri = resolveLiveRoomWatchUri(room);
    if (uri == null) {
      messenger.showSnackBar(
        const SnackBar(content: Text('当前直播间暂无可打开的真实链接')),
      );
      return;
    }

    try {
      final launched = await launchUrl(
        uri,
        mode: LaunchMode.inAppBrowserView,
      );
      if (!launched && mounted) {
        messenger.showSnackBar(
          const SnackBar(content: Text('当前直播间暂无可打开的真实链接')),
        );
      }
    } catch (_) {
      if (!mounted) {
        return;
      }
      messenger.showSnackBar(
        const SnackBar(content: Text('当前直播间暂无可打开的真实链接')),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: widget.controller,
      builder: (BuildContext context, _) {
        return RefreshIndicator(
          onRefresh: () => widget.controller.refresh(),
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.only(bottom: 100),
            children: <Widget>[
              MobileHeader(
                eyebrow: '直播预览 · 自动刷新',
                title: '实时监控墙',
                userInitials: widget.userInitials,
                onNotificationsPressed: widget.onOpenLogs,
                onProfilePressed: widget.onOpenProfile,
                trailing: Wrap(
                  spacing: 12,
                  runSpacing: 12,
                  children: <Widget>[
                    FilledButton.tonalIcon(
                      onPressed: _showAddRoomDialog,
                      icon: const Icon(Icons.add_rounded),
                      label: const Text('添加监控'),
                    ),
                    FilledButton.tonalIcon(
                      onPressed: () {
                        setState(() {
                          _paused = !_paused;
                          widget.controller.setActive(!_paused);
                        });
                      },
                      icon: Icon(
                        _paused
                            ? Icons.play_arrow_rounded
                            : Icons.pause_rounded,
                      ),
                      label: Text(_paused ? '恢复刷新' : '暂停刷新'),
                    ),
                  ],
                ),
              ),
              if (widget.controller.isLoading && !widget.controller.hasData)
                const Padding(
                  padding: EdgeInsets.symmetric(horizontal: 16),
                  child: SkeletonCard(height: 280),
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
              else if (widget.controller.filteredRooms.isEmpty)
                const Padding(
                  padding: EdgeInsets.symmetric(horizontal: 16),
                  child: AppEmptyState(),
                )
              else
                LayoutBuilder(
                  builder: (BuildContext context, BoxConstraints constraints) {
                    final isTablet = constraints.maxWidth >= 900;
                    final rooms = widget.controller.filteredRooms;
                    return GridView.builder(
                      shrinkWrap: true,
                      physics: const NeverScrollableScrollPhysics(),
                      padding: const EdgeInsets.symmetric(horizontal: 16),
                      itemCount: rooms.length,
                      gridDelegate:
                          SliverGridDelegateWithFixedCrossAxisCount(
                        crossAxisCount: isTablet ? 2 : 1,
                        crossAxisSpacing: 12,
                        mainAxisSpacing: 12,
                        childAspectRatio: isTablet ? 0.96 : 0.82,
                      ),
                      itemBuilder: (BuildContext context, int index) {
                        final room = rooms[index];
                        return RoomPreviewCard(
                          room: room,
                          session: widget.controller.sessionForRoom(room.id),
                          recentEvent: widget.controller.recentEventForRoom(room),
                          onWatchLive: () => _openLiveRoom(room),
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
                        );
                      },
                    );
                  },
                ),
            ],
          ),
        );
      },
    );
  }
}
