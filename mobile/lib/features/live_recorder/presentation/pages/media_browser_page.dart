import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/utils/formatters.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';
import 'package:live_recorder_mobile/core/widgets/app_empty_state.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/operation_progress_sheet.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/detail_controllers.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/operations_controller.dart';
import 'package:url_launcher/url_launcher.dart';

enum _FileAction { preview, download, transcode }

class MediaBrowserPage extends StatefulWidget {
  const MediaBrowserPage({
    super.key,
    required this.controller,
    this.operationsController,
  });

  final MediaBrowserController controller;

  /// Tracks the transcode job the backend now returns instead of running the
  /// ffmpeg work inline.
  final OperationsController? operationsController;

  @override
  State<MediaBrowserPage> createState() => _MediaBrowserPageState();
}

class _MediaBrowserPageState extends State<MediaBrowserPage> {
  CancelToken? _transcodeToken;

  @override
  void initState() {
    super.initState();
    if (!widget.controller.hasData) {
      widget.controller.refresh(path: '');
    }
  }

  @override
  void dispose() {
    _transcodeToken?.cancel();
    widget.controller.dispose();
    super.dispose();
  }

  Future<void> _openFile(String relativePath, {bool download = false}) async {
    final uri = widget.controller.fileUri(relativePath, download: download);
    await launchUrl(uri, mode: LaunchMode.externalApplication);
  }

  Future<void> _showFileDetails(MediaBrowserItem item) async {
    final _FileAction? action = await showModalBottomSheet<_FileAction>(
      context: context,
      isScrollControlled: true,
      showDragHandle: true,
      builder: (BuildContext context) {
        return _FileDetailsSheet(item: item, controller: widget.controller);
      },
    );

    if (action == null || !mounted) {
      return;
    }

    if (action == _FileAction.preview) {
      await _openFile(item.relativePath);
    } else if (action == _FileAction.download) {
      await _openFile(item.relativePath, download: true);
    } else if (action == _FileAction.transcode) {
      await _transcodeFile(item);
    }
  }

  /// 提交转码 is a background job now: show the progress sheet with a real 取消
  /// action that hits the cancel endpoint.
  Future<void> _transcodeFile(MediaBrowserItem item) async {
    final OperationsController? operations = widget.operationsController;
    final ScaffoldMessengerState messenger = ScaffoldMessenger.of(context);
    final ValueNotifier<OperationProgressData> progress =
        ValueNotifier<OperationProgressData>(
          OperationProgressData(
            title: '视频转码',
            stage: '正在提交',
            message: item.name,
          ),
        );

    final CancelToken token = CancelToken();
    _transcodeToken = token;
    OperationJob? submitted;

    final Future<void> sheet = showOperationProgressSheet(
      context,
      progress: progress,
      onCancel: () async {
        token.cancel();
        final OperationJob? job = submitted;
        if (job != null && operations != null) {
          final OperationJob updated = await operations.cancel(job.id);
          progress.value = OperationProgressData.fromJob(
            updated,
            title: '视频转码',
          );
        }
      },
    );

    try {
      final OperationJob job = await widget.controller.transcodeFile(
        item.relativePath,
        cancelToken: token,
      );
      submitted = job;
      progress.value = OperationProgressData.fromJob(job, title: '视频转码');

      if (operations == null) {
        final String message = (job.message ?? '').trim();
        messenger.showSnackBar(
          SnackBar(content: Text(message.isEmpty ? '转码任务已提交' : message)),
        );
      } else {
        operations.track(
          job,
          onSettled: (OperationJob settled) {
            progress.value = OperationProgressData.fromJob(
              settled,
              title: '视频转码',
            );
            final String error = (settled.errorMessage ?? '').trim();
            messenger.showSnackBar(
              SnackBar(
                content: Text(error.isEmpty ? '转码任务已完成' : '转码任务失败：$error'),
              ),
            );
          },
        );
      }
    } on ApiCancelledException {
      progress.value = progress.value.asCancelled();
    } catch (error) {
      progress.value = progress.value.asSubmitFailed(apiErrorMessage(error));
    } finally {
      if (identical(_transcodeToken, token)) {
        _transcodeToken = null;
      }
    }

    await sheet;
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
            onRefresh: () =>
                widget.controller.refresh(path: widget.controller.currentPath),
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
                      children: response.breadcrumbs
                          .map((MediaBrowserBreadcrumb crumb) {
                            return ActionChip(
                              label: Text(crumb.label),
                              onPressed: () => widget.controller.refresh(
                                path: crumb.relativePath,
                              ),
                            );
                          })
                          .toList(growable: false),
                    ),
                  ),
                if (widget.controller.isLoading && !widget.controller.hasData)
                  const SkeletonCard(height: 220)
                else if (widget.controller.errorMessage != null &&
                    !widget.controller.hasData)
                  AppErrorCard(
                    message: widget.controller.errorMessage!,
                    onRetry: () {
                      widget.controller.refresh(
                        path: widget.controller.currentPath,
                      );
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
                    final isDirectory =
                        type == 'directory' ||
                        type == 'dir' ||
                        type == 'folder';
                    return Padding(
                      padding: const EdgeInsets.only(bottom: 12),
                      child: AppCard(
                        onTap: isDirectory
                            ? () => widget.controller.refresh(
                                path: item.relativePath,
                              )
                            : () => _showFileDetails(item),
                        child: Row(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: <Widget>[
                            Container(
                              width: 44,
                              height: 44,
                              decoration: BoxDecoration(
                                color: isDirectory
                                    ? const Color(0xFFEFF6FF)
                                    : const Color(0xFFF8FAFC),
                                borderRadius: BorderRadius.circular(14),
                              ),
                              child: Icon(
                                isDirectory
                                    ? Icons.folder_rounded
                                    : Icons.insert_drive_file_rounded,
                                color: isDirectory
                                    ? const Color(0xFF2563EB)
                                    : const Color(0xFF64748B),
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
                                      _FileChip(
                                        label: '大小',
                                        value: formatBytes(item.sizeBytes),
                                      ),
                                      _FileChip(
                                        label: '修改时间',
                                        value: formatDateTime(item.modifiedAt),
                                      ),
                                    ],
                                  ),
                                ],
                              ),
                            ),
                            if (!isDirectory)
                              PopupMenuButton<String>(
                                onSelected: (String value) {
                                  switch (value) {
                                    case 'details':
                                      _showFileDetails(item);
                                      return;
                                    case 'preview':
                                      _openFile(item.relativePath);
                                      return;
                                    case 'download':
                                      _openFile(
                                        item.relativePath,
                                        download: true,
                                      );
                                      return;
                                    case 'transcode':
                                      _transcodeFile(item);
                                      return;
                                  }
                                },
                                itemBuilder: (BuildContext context) =>
                                    <PopupMenuEntry<String>>[
                                      const PopupMenuItem(
                                        value: 'details',
                                        child: Text('文件信息'),
                                      ),
                                      if (item.canPreview)
                                        const PopupMenuItem(
                                          value: 'preview',
                                          child: Text('预览'),
                                        ),
                                      const PopupMenuItem(
                                        value: 'download',
                                        child: Text('下载'),
                                      ),
                                      if (item.canTranscode)
                                        const PopupMenuItem(
                                          value: 'transcode',
                                          child: Text('提交转码'),
                                        ),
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

/// Loads the per-file metadata on demand: `/api/media/browser` is listing only
/// and the details come from `GET /api/media/metadata?path=`.
class _FileDetailsSheet extends StatefulWidget {
  const _FileDetailsSheet({required this.item, required this.controller});

  final MediaBrowserItem item;
  final MediaBrowserController controller;

  @override
  State<_FileDetailsSheet> createState() => _FileDetailsSheetState();
}

class _FileDetailsSheetState extends State<_FileDetailsSheet> {
  CancelToken? _token;
  MediaFileMetadata? _metadata;
  String? _errorMessage;
  bool _loading = true;

  @override
  void initState() {
    super.initState();
    _loadMetadata();
  }

  @override
  void dispose() {
    _token?.cancel();
    super.dispose();
  }

  Future<void> _loadMetadata() async {
    final CancelToken token = CancelToken();
    _token = token;
    try {
      final MediaFileMetadata metadata = await widget.controller.loadMetadata(
        widget.item.relativePath,
        cancelToken: token,
      );
      if (!mounted) {
        return;
      }
      setState(() {
        _metadata = metadata;
        _loading = false;
      });
    } on ApiCancelledException {
      // Sheet was closed while the metadata was loading.
    } catch (error) {
      if (!mounted) {
        return;
      }
      setState(() {
        _errorMessage = apiErrorMessage(error);
        _loading = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final MediaBrowserItem item = widget.item;
    final MediaFileMetadata? metadata = _metadata;
    final bool canPreview = metadata?.canPreview ?? item.canPreview;
    final bool canTranscode = metadata?.canTranscode ?? item.canTranscode;

    return SafeArea(
      top: false,
      child: Padding(
        padding: const EdgeInsets.fromLTRB(20, 4, 20, 20),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: <Widget>[
            Text(
              item.name,
              style: const TextStyle(
                color: Color(0xFF0F172A),
                fontSize: 18,
                fontWeight: FontWeight.w800,
              ),
            ),
            const SizedBox(height: 16),
            if (_errorMessage != null)
              Text(
                '读取文件信息失败：$_errorMessage',
                style: const TextStyle(color: Color(0xFFDC2626), height: 1.5),
              )
            else if (_loading)
              const Row(
                children: <Widget>[
                  SizedBox(
                    width: 16,
                    height: 16,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  ),
                  SizedBox(width: 10),
                  Text('读取文件信息…', style: TextStyle(color: Color(0xFF64748B))),
                ],
              )
            else ...<Widget>[
              _FileInfoRow(
                label: '类型',
                value: valueOrDash(metadata?.type ?? item.type),
              ),
              _FileInfoRow(
                label: '大小',
                value: formatBytes(metadata?.sizeBytes ?? item.sizeBytes),
              ),
              _FileInfoRow(
                label: '修改时间',
                value: formatDateTime(metadata?.modifiedAt ?? item.modifiedAt),
              ),
              _FileInfoRow(
                label: '时长',
                value: formatDurationSeconds(metadata?.durationSeconds),
              ),
              _FileInfoRow(label: '路径', value: valueOrDash(item.relativePath)),
            ],
            const SizedBox(height: 16),
            Row(
              mainAxisAlignment: MainAxisAlignment.end,
              children: <Widget>[
                if (canPreview)
                  TextButton(
                    onPressed: () =>
                        Navigator.of(context).pop(_FileAction.preview),
                    child: const Text('预览'),
                  ),
                TextButton(
                  onPressed: () =>
                      Navigator.of(context).pop(_FileAction.download),
                  child: const Text('下载'),
                ),
                if (canTranscode)
                  FilledButton.tonal(
                    onPressed: () =>
                        Navigator.of(context).pop(_FileAction.transcode),
                    child: const Text('提交转码'),
                  ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}

class _FileInfoRow extends StatelessWidget {
  const _FileInfoRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          SizedBox(
            width: 72,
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
                height: 1.4,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _FileChip extends StatelessWidget {
  const _FileChip({required this.label, required this.value});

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
