import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_scope.dart';
import 'package:live_recorder_mobile/core/widgets/app_empty_state.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/app_search_bar.dart';
import 'package:live_recorder_mobile/core/widgets/mobile_header.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/main_controllers.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/recording_detail_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/widgets/recording_file_card.dart';
import 'package:url_launcher/url_launcher.dart';

class RecordingsPage extends StatefulWidget {
  const RecordingsPage({
    super.key,
    required this.controller,
    required this.userInitials,
    required this.onOpenLogs,
    required this.onOpenProfile,
  });

  final RecordingsController controller;
  final String userInitials;
  final VoidCallback onOpenLogs;
  final VoidCallback onOpenProfile;

  @override
  State<RecordingsPage> createState() => _RecordingsPageState();
}

class _RecordingsPageState extends State<RecordingsPage> {
  late final TextEditingController _searchController = TextEditingController(
    text: widget.controller.query,
  );

  @override
  void initState() {
    super.initState();
    if (!widget.controller.hasData) {
      widget.controller.refresh();
    }
  }

  @override
  void dispose() {
    _searchController.dispose();
    super.dispose();
  }

  Future<void> _openDownload(RecordTask task) async {
    final uri = widget.controller.downloadUriForTask(task);
    if (uri == null) {
      if (!mounted) {
        return;
      }
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(const SnackBar(content: Text('当前录像文件无法映射到下载接口。')));
      return;
    }
    await launchUrl(uri, mode: LaunchMode.externalApplication);
  }

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: widget.controller,
      builder: (BuildContext context, _) {
        final tasks = widget.controller.filteredTasks;
        return RefreshIndicator(
          onRefresh: () => widget.controller.refresh(),
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.only(bottom: 100),
            children: <Widget>[
              MobileHeader(
                eyebrow: '转码 · 归档 · 下载',
                title: '录像文件',
                userInitials: widget.userInitials,
                onNotificationsPressed: widget.onOpenLogs,
                onProfilePressed: widget.onOpenProfile,
              ),
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: 16),
                child: AppSearchBar(
                  controller: _searchController,
                  hintText: '搜索文件名 / 直播间',
                  onChanged: widget.controller.setQuery,
                ),
              ),
              const SizedBox(height: 12),
              if (widget.controller.isLoading && !widget.controller.hasData)
                const Padding(
                  padding: EdgeInsets.symmetric(horizontal: 16),
                  child: SkeletonCard(height: 160),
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
              else if (tasks.isEmpty)
                const Padding(
                  padding: EdgeInsets.symmetric(horizontal: 16),
                  child: AppEmptyState(),
                )
              else
                ...tasks.map((RecordTask task) {
                  return Padding(
                    padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
                    child: RecordingFileCard(
                      task: task,
                      detail: widget.controller.cachedDetail(task.id),
                      onVisible: () =>
                          widget.controller.ensureDetailLoaded(task.id),
                      onTap: () {
                        final dependencies = AppScope.of(context);
                        Navigator.of(context).push(
                          MaterialPageRoute<void>(
                            builder: (_) => RecordingDetailPage(
                              dependencies: dependencies,
                              taskId: task.id,
                            ),
                          ),
                        );
                      },
                      onDownload: () => _openDownload(task),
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
