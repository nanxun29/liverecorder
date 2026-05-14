import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/utils/formatters.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';
import 'package:live_recorder_mobile/core/widgets/app_empty_state.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/detail_controllers.dart';
import 'package:url_launcher/url_launcher.dart';

class MediaBrowserPage extends StatefulWidget {
  const MediaBrowserPage({
    super.key,
    required this.controller,
  });

  final MediaBrowserController controller;

  @override
  State<MediaBrowserPage> createState() => _MediaBrowserPageState();
}

class _MediaBrowserPageState extends State<MediaBrowserPage> {
  @override
  void initState() {
    super.initState();
    if (!widget.controller.hasData) {
      widget.controller.refresh(path: '');
    }
  }

  @override
  void dispose() {
    widget.controller.dispose();
    super.dispose();
  }

  Future<void> _openFile(String relativePath, {bool download = false}) async {
    final uri = widget.controller.fileUri(relativePath, download: download);
    await launchUrl(uri, mode: LaunchMode.externalApplication);
  }

  Future<void> _transcodeFile(String relativePath) async {
    try {
      final message = await widget.controller.transcodeFile(relativePath);
      if (!mounted) {
        return;
      }
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(message)));
    } catch (error) {
      if (!mounted) {
        return;
      }
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(error.toString())));
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('文件浏览')),
      body: ListenableBuilder(
        listenable: widget.controller,
        builder: (BuildContext context, _) {
          final response = widget.controller.response;
          return RefreshIndicator(
            onRefresh: () => widget.controller.refresh(path: widget.controller.currentPath),
            child: ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.all(16),
              children: <Widget>[
                if (response != null && response.breadcrumbs.isNotEmpty)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 12),
                    child: Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      children: response.breadcrumbs.map((MediaBrowserBreadcrumb crumb) {
                        return ActionChip(
                          label: Text(crumb.label),
                          onPressed: () => widget.controller.refresh(path: crumb.relativePath),
                        );
                      }).toList(growable: false),
                    ),
                  ),
                if (widget.controller.isLoading && !widget.controller.hasData)
                  const SkeletonCard(height: 220)
                else if (widget.controller.errorMessage != null && !widget.controller.hasData)
                  AppErrorCard(
                    message: widget.controller.errorMessage!,
                    onRetry: () {
                      widget.controller.refresh(path: widget.controller.currentPath);
                    },
                  )
                else if (response == null || response.items.isEmpty)
                  const AppEmptyState(
                    title: '目录为空',
                    description: '当前路径下没有可展示的真实文件或目录。',
                  )
                else
                  ...response.items.map((MediaBrowserItem item) {
                    final type = item.type.toLowerCase();
                    final isDirectory = type == 'directory' || type == 'dir' || type == 'folder';
                    return Padding(
                      padding: const EdgeInsets.only(bottom: 12),
                      child: AppCard(
                        onTap: isDirectory ? () => widget.controller.refresh(path: item.relativePath) : null,
                        child: Row(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: <Widget>[
                            Container(
                              width: 44,
                              height: 44,
                              decoration: BoxDecoration(
                                color: isDirectory ? const Color(0xFFEFF6FF) : const Color(0xFFF8FAFC),
                                borderRadius: BorderRadius.circular(14),
                              ),
                              child: Icon(
                                isDirectory ? Icons.folder_rounded : Icons.insert_drive_file_rounded,
                                color: isDirectory ? const Color(0xFF2563EB) : const Color(0xFF64748B),
                              ),
                            ),
                            const SizedBox(width: 14),
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: <Widget>[
                                  Text(
                                    item.name,
                                    style: const TextStyle(
                                      color: Color(0xFF0F172A),
                                      fontWeight: FontWeight.w700,
                                    ),
                                  ),
                                  const SizedBox(height: 6),
                                  Wrap(
                                    spacing: 8,
                                    runSpacing: 8,
                                    children: <Widget>[
                                      _FileChip(label: '类型', value: item.type),
                                      _FileChip(label: '大小', value: formatBytes(item.sizeBytes)),
                                      _FileChip(label: '修改时间', value: formatDateTime(item.modifiedAt)),
                                    ],
                                  ),
                                ],
                              ),
                            ),
                            if (!isDirectory)
                              PopupMenuButton<String>(
                                onSelected: (String value) {
                                  switch (value) {
                                    case 'preview':
                                      _openFile(item.relativePath);
                                      return;
                                    case 'download':
                                      _openFile(item.relativePath, download: true);
                                      return;
                                    case 'transcode':
                                      _transcodeFile(item.relativePath);
                                      return;
                                  }
                                },
                                itemBuilder: (BuildContext context) => <PopupMenuEntry<String>>[
                                  if (item.canPreview) const PopupMenuItem(value: 'preview', child: Text('预览')),
                                  const PopupMenuItem(value: 'download', child: Text('下载')),
                                  if (item.canTranscode) const PopupMenuItem(value: 'transcode', child: Text('提交转码')),
                                ],
                              ),
                          ],
                        ),
                      ),
                    );
                  }),
              ],
            ),
          );
        },
      ),
    );
  }
}

class _FileChip extends StatelessWidget {
  const _FileChip({
    required this.label,
    required this.value,
  });

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: const Color(0xFFF8FAFC),
        borderRadius: BorderRadius.circular(12),
      ),
      child: Text(
        '$label · $value',
        style: const TextStyle(
          color: Color(0xFF475569),
          fontSize: 12,
          fontWeight: FontWeight.w600,
        ),
      ),
    );
  }
}
