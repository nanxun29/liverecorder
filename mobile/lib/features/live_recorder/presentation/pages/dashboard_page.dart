import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_scope.dart';
import 'package:live_recorder_mobile/core/utils/recovery_formatters.dart';
import 'package:live_recorder_mobile/core/widgets/app_empty_state.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/metric_card.dart';
import 'package:live_recorder_mobile/core/widgets/mobile_header.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/main_controllers.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/room_detail_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/widgets/cluster_status_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/widgets/room_card.dart';

class DashboardPage extends StatefulWidget {
  const DashboardPage({
    super.key,
    required this.controller,
    required this.userInitials,
    required this.onOpenLogs,
    required this.onOpenProfile,
  });

  final DashboardController controller;
  final String userInitials;
  final VoidCallback onOpenLogs;
  final VoidCallback onOpenProfile;

  @override
  State<DashboardPage> createState() => _DashboardPageState();
}

class _DashboardPageState extends State<DashboardPage> {
  @override
  void initState() {
    super.initState();
    if (!widget.controller.hasData) {
      widget.controller.refresh();
    }
  }

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: widget.controller,
      builder: (BuildContext context, _) {
        final buckets = widget.controller.throughputBuckets;
        final hasThroughput = buckets.any((int value) => value > 0);
        final maxBucket = hasThroughput
            ? buckets.reduce((int a, int b) => a > b ? a : b)
            : 0;

        return RefreshIndicator(
          onRefresh: () => widget.controller.refresh(),
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.only(bottom: 100),
            children: <Widget>[
              MobileHeader(
                eyebrow: 'LiveRecorder · 安卓端',
                title: '监控大盘',
                userInitials: widget.userInitials,
                onNotificationsPressed: widget.onOpenLogs,
                onProfilePressed: widget.onOpenProfile,
              ),
              if (widget.controller.isLoading && !widget.controller.hasData)
                const Padding(
                  padding: EdgeInsets.symmetric(horizontal: 16),
                  child: Column(
                    children: <Widget>[
                      SkeletonCard(height: 140),
                      SizedBox(height: 16),
                      SkeletonCard(height: 180),
                    ],
                  ),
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
              else ...<Widget>[
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 16),
                  child: ClusterStatusCard(
                    healthLabel: formatStorageHealthLabel(
                      widget.controller.recoveryOverview?.storage,
                    ),
                    nodeCountLabel: widget.controller.clusterNodeCountLabel,
                    concurrentRecordingLabel:
                        widget.controller.concurrentRecordingLabel,
                    storageLabel: formatStorageUsageLabel(
                      widget.controller.recoveryOverview?.storage,
                    ),
                  ),
                ),
                const SizedBox(height: 16),
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 16),
                  child: GridView.builder(
                    shrinkWrap: true,
                    physics: const NeverScrollableScrollPhysics(),
                    itemCount: 4,
                    gridDelegate:
                        const SliverGridDelegateWithFixedCrossAxisCount(
                          crossAxisCount: 2,
                          crossAxisSpacing: 12,
                          mainAxisSpacing: 12,
                          mainAxisExtent: 180,
                        ),
                    itemBuilder: (BuildContext context, int index) {
                      final cards = <Widget>[
                        MetricCard(
                          label: '在线直播间',
                          value: '${widget.controller.onlineRoomCount}',
                          description: '来自 /api/live-rooms 的实时状态统计',
                          trendValue: widget.controller.rooms.isEmpty
                              ? 0.08
                              : widget.controller.onlineRoomCount /
                                    widget.controller.rooms.length,
                        ),
                        MetricCard(
                          label: '录制中任务',
                          value:
                              '${widget.controller.activeRecordingTaskCount}',
                          description: '启动中、录制中、处理中任务总数',
                          trendValue: widget.controller.tasks.isEmpty
                              ? 0.08
                              : widget.controller.activeRecordingTaskCount /
                                    widget.controller.tasks.length,
                        ),
                        MetricCard(
                          label: '今日新增录像',
                          value: '${widget.controller.todayRecordingCount}',
                          description: '基于真实 task.createdAt 统计',
                          trendValue: widget.controller.todayRecordingCount == 0
                              ? 0.08
                              : 0.45,
                        ),
                        MetricCard(
                          label: '异常告警',
                          value: '${widget.controller.alertCount}',
                          description: '恢复中心与失败任务数量',
                          color: const Color(0xFFDC2626),
                          trendValue: widget.controller.alertCount == 0
                              ? 0.08
                              : 0.75,
                        ),
                      ];
                      return cards[index];
                    },
                  ),
                ),
                const SizedBox(height: 16),
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 16),
                  child: Card(
                    child: Padding(
                      padding: const EdgeInsets.all(18),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: <Widget>[
                          const Text(
                            '录制吞吐',
                            style: TextStyle(
                              color: Color(0xFF0F172A),
                              fontSize: 18,
                              fontWeight: FontWeight.w800,
                            ),
                          ),
                          const SizedBox(height: 6),
                          const Text(
                            '近 8 小时',
                            style: TextStyle(color: Color(0xFF64748B)),
                          ),
                          const SizedBox(height: 18),
                          if (!hasThroughput)
                            const AppEmptyState(
                              title: '暂无吞吐数据',
                              description: '当前 8 小时窗口内没有可统计的真实录制任务。',
                            )
                          else
                            SizedBox(
                              height: 140,
                              child: Row(
                                crossAxisAlignment: CrossAxisAlignment.end,
                                children: buckets
                                    .map((int value) {
                                      final ratio = maxBucket == 0
                                          ? 0.08
                                          : value / maxBucket;
                                      return Expanded(
                                        child: Padding(
                                          padding: const EdgeInsets.symmetric(
                                            horizontal: 4,
                                          ),
                                          child: Column(
                                            mainAxisAlignment:
                                                MainAxisAlignment.end,
                                            children: <Widget>[
                                              Text(
                                                '$value',
                                                style: const TextStyle(
                                                  color: Color(0xFF64748B),
                                                  fontSize: 12,
                                                ),
                                              ),
                                              const SizedBox(height: 8),
                                              Container(
                                                height: 18 + (ratio * 90),
                                                decoration: BoxDecoration(
                                                  color: const Color(
                                                    0xFF2563EB,
                                                  ),
                                                  borderRadius:
                                                      BorderRadius.circular(12),
                                                ),
                                              ),
                                            ],
                                          ),
                                        ),
                                      );
                                    })
                                    .toList(growable: false),
                              ),
                            ),
                        ],
                      ),
                    ),
                  ),
                ),
                const SizedBox(height: 16),
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 16),
                  child: Text(
                    '重点直播间',
                    style: Theme.of(context).textTheme.titleLarge?.copyWith(
                      fontWeight: FontWeight.w800,
                      color: const Color(0xFF0F172A),
                    ),
                  ),
                ),
                const SizedBox(height: 12),
                if (widget.controller.focusRooms.isEmpty)
                  const Padding(
                    padding: EdgeInsets.symmetric(horizontal: 16),
                    child: AppEmptyState(),
                  )
                else
                  ...widget.controller.focusRooms.map((room) {
                    return Padding(
                      padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
                      child: RoomCard(
                        room: room,
                        session: widget.controller.activeSessionForRoom(
                          room.id,
                        ),
                        recentEvent:
                            room.lastAutoStartDecisionSummary ?? '暂无事件',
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
            ],
          ),
        );
      },
    );
  }
}
