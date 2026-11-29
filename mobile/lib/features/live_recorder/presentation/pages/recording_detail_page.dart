import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_dependencies.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/utils/formatters.dart';
import 'package:live_recorder_mobile/core/utils/status_labels.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';
import 'package:live_recorder_mobile/core/widgets/app_empty_state.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/core/widgets/status_badge.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/detail_controllers.dart';
import 'package:url_launcher/url_launcher.dart';

class RecordingDetailPage extends StatefulWidget {
  const RecordingDetailPage({
    super.key,
    required this.dependencies,
    required this.taskId,
  });

  final AppDependencies dependencies;
  final String taskId;

  @override
  State<RecordingDetailPage> createState() => _RecordingDetailPageState();
}

class _RecordingDetailPageState extends State<RecordingDetailPage> {
  late final RecordingDetailController _controller = RecordingDetailController(
    recordingsRepository: widget.dependencies.recordingsRepository,
    settingsRepository: widget.dependencies.settingsRepository,
    mediaRepository: widget.dependencies.mediaRepository,
    taskId: widget.taskId,
  );
  bool _previewLoading = false;
  CancelToken? _previewToken;

  @override
  void initState() {
    super.initState();
    _controller.refresh();
  }

  @override
  void dispose() {
    _previewToken?.cancel();
    _controller.dispose();
    super.dispose();
  }

  Future<void> _openPreview() async {
    final ScaffoldMessengerState messenger = ScaffoldMessenger.of(context);
    final CancelToken token = CancelToken();
    _previewToken?.cancel();
    _previewToken = token;

    setState(() {
      _previewLoading = true;
    });

    try {
      final ticket = await _controller.createPreviewTicket(cancelToken: token);
      if (ticket.url.isEmpty) {
        throw Exception('预览地址为空。');
      }
      await launchUrl(
        Uri.parse(ticket.url),
        mode: LaunchMode.externalApplication,
      );
    } on ApiCancelledException {
      messenger.showSnackBar(const SnackBar(content: Text('打开预览已取消')));
    } catch (error) {
      messenger.showSnackBar(SnackBar(content: Text(apiErrorMessage(error))));
    } finally {
      if (identical(_previewToken, token)) {
        _previewToken = null;
        if (mounted) {
          setState(() {
            _previewLoading = false;
          });
        }
      }
    }
  }

  void _cancelPreview() {
    _previewToken?.cancel();
  }

  Future<void> _openDownload() async {
    final uri = _controller.downloadUri;
    if (uri == null) {
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(const SnackBar(content: Text('当前任务暂无可下载文件。')));
      return;
    }
    await launchUrl(uri, mode: LaunchMode.externalApplication);
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('录像详情')),
      body: ListenableBuilder(
        listenable: _controller,
        builder: (BuildContext context, _) {
          final detail = _controller.detail;
          final task = detail?.task;
          final result = detail?.result;

          return RefreshIndicator(
            onRefresh: () => _controller.refresh(),
            child: ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.all(16),
              children: <Widget>[
                if (_controller.isLoading && !_controller.hasData)
                  const SkeletonCard(height: 240)
                else if (_controller.errorMessage != null &&
                    !_controller.hasData)
                  AppErrorCard(
                    message: _controller.errorMessage!,
                    onRetry: () {
                      _controller.refresh();
                    },
                  )
                else if (detail == null || task == null)
                  const AppEmptyState(
                    title: '暂无录像详情',
                    description: '当前任务没有返回可展示的真实详情。',
                  )
                else ...<Widget>[
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        Row(
                          children: <Widget>[
                            Expanded(
                              child: Text(
                                (task.outputFilePath ?? '')
                                        .split(RegExp(r'[\\/]'))
                                        .last
                                        .isEmpty
                                    ? '--'
                                    : (task.outputFilePath ?? '')
                                          .split(RegExp(r'[\\/]'))
                                          .last,
                                style: const TextStyle(
                                  color: Color(0xFF0F172A),
                                  fontSize: 18,
                                  fontWeight: FontWeight.w800,
                                ),
                              ),
                            ),
                            StatusBadge(
                              status: task.status,
                              context: 'task',
                              label: taskStatusLabel(task.status),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: <Widget>[
                            _DetailChip(
                              label: '直播间',
                              value: task.liveRoomTitle.isEmpty
                                  ? '--'
                                  : task.liveRoomTitle,
                            ),
                            _DetailChip(
                              label: 'Room ID',
                              value: task.roomId.isEmpty ? '--' : task.roomId,
                            ),
                            _DetailChip(
                              label: '清晰度',
                              value: qualityLabel(task.preferredQuality),
                            ),
                            _DetailChip(
                              label: '输出格式',
                              value: outputFormatLabel(task.outputFormat),
                            ),
                            _DetailChip(
                              label: '创建时间',
                              value: formatDateTime(task.createdAt),
                            ),
                            _DetailChip(
                              label: '录制时长',
                              value: formatDurationSeconds(
                                result?.durationSeconds ?? task.durationSeconds,
                              ),
                            ),
                          ],
                        ),
                        if ((task.errorMessage ?? '')
                            .trim()
                            .isNotEmpty) ...<Widget>[
                          const SizedBox(height: 12),
                          Text(
                            task.errorMessage!,
                            style: const TextStyle(
                              color: Color(0xFFDC2626),
                              height: 1.5,
                            ),
                          ),
                        ],
                        const SizedBox(height: 16),
                        Wrap(
                          spacing: 12,
                          runSpacing: 12,
                          children: <Widget>[
                            FilledButton.tonalIcon(
                              onPressed: _previewLoading ? null : _openPreview,
                              icon: const Icon(
                                Icons.play_circle_outline_rounded,
                              ),
                              label: Text(_previewLoading ? '打开中...' : '预览'),
                            ),
                            if (_previewLoading)
                              TextButton.icon(
                                onPressed: _cancelPreview,
                                icon: const Icon(Icons.close_rounded, size: 16),
                                label: const Text('取消'),
                              ),
                            FilledButton.icon(
                              onPressed: _openDownload,
                              icon: const Icon(Icons.download_rounded),
                              label: const Text('下载'),
                            ),
                          ],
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
                          '结果信息',
                          style: TextStyle(
                            color: Color(0xFF0F172A),
                            fontSize: 18,
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        const SizedBox(height: 16),
                        if (result == null)
                          const AppEmptyState(
                            title: '暂无结果',
                            description: '任务仍在处理中，或后端尚未返回结果对象。',
                          )
                        else
                          Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: <Widget>[
                              _DetailRow(
                                label: '文件路径',
                                value: result.filePath.isEmpty
                                    ? '--'
                                    : result.filePath,
                              ),
                              _DetailRow(
                                label: '文件大小',
                                value: formatBytes(result.fileSizeBytes),
                              ),
                              _DetailRow(
                                label: '时长',
                                value: formatDurationSeconds(
                                  result.durationSeconds,
                                ),
                              ),
                              _DetailRow(
                                label: '最终状态',
                                value: taskStatusLabel(result.finalStatus),
                              ),
                              _DetailRow(
                                label: '上传状态',
                                value: uploadStatusLabel(result.uploadStatus),
                              ),
                              _DetailRow(
                                label: '最近上传时间',
                                value: formatDateTime(result.lastUploadedAt),
                              ),
                              _DetailRow(
                                label: '远端视频路径',
                                value: valueOrDash(result.remoteVideoPath),
                              ),
                              if ((result.errorMessage ?? '').trim().isNotEmpty)
                                _DetailRow(
                                  label: '错误信息',
                                  value: result.errorMessage!,
                                ),
                              if ((result.uploadErrorMessage ?? '')
                                  .trim()
                                  .isNotEmpty)
                                _DetailRow(
                                  label: '上传错误',
                                  value: result.uploadErrorMessage!,
                                ),
                            ],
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
                          '任务日志',
                          style: TextStyle(
                            color: Color(0xFF0F172A),
                            fontSize: 18,
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        const SizedBox(height: 16),
                        if (detail.logs.isEmpty)
                          const AppEmptyState(
                            title: '暂无日志',
                            description: '当前任务没有返回附带日志。',
                          )
                        else
                          ...detail.logs.map((SystemLog log) {
                            return Padding(
                              padding: const EdgeInsets.only(bottom: 12),
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: <Widget>[
                                  Row(
                                    children: <Widget>[
                                      Expanded(
                                        child: Text(
                                          log.message,
                                          style: const TextStyle(
                                            color: Color(0xFF0F172A),
                                            fontWeight: FontWeight.w700,
                                          ),
                                        ),
                                      ),
                                      Text(
                                        formatDateTime(log.createdAt),
                                        style: const TextStyle(
                                          color: Color(0xFF94A3B8),
                                          fontSize: 12,
                                        ),
                                      ),
                                    ],
                                  ),
                                  const SizedBox(height: 6),
                                  Text(
                                    log.detail?.trim().isEmpty ?? true
                                        ? log.category
                                        : '${log.category} · ${log.detail}',
                                    style: const TextStyle(
                                      color: Color(0xFF64748B),
                                      height: 1.5,
                                    ),
                                  ),
                                  const Divider(height: 20),
                                ],
                              ),
                            );
                          }),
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

class _DetailChip extends StatelessWidget {
  const _DetailChip({required this.label, required this.value});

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
