import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_dependencies.dart';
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
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/media_browser_page.dart';

class StoragePage extends StatefulWidget {
  const StoragePage({
    super.key,
    required this.controller,
    required this.dependencies,
  });

  final StorageController controller;
  final AppDependencies dependencies;

  @override
  State<StoragePage> createState() => _StoragePageState();
}

class _StoragePageState extends State<StoragePage> {
  bool _runningCleanup = false;
  CancelToken? _cleanupToken;

  @override
  void initState() {
    super.initState();
    if (!widget.controller.hasData) {
      widget.controller.refresh();
    }
  }

  @override
  void dispose() {
    _cleanupToken?.cancel();
    widget.controller.dispose();
    super.dispose();
  }

  Future<void> _runCleanup() async {
    final OperationsController operations =
        widget.dependencies.operationsController;
    final ScaffoldMessengerState messenger = ScaffoldMessenger.of(context);

    setState(() {
      _runningCleanup = true;
    });

    final CancelToken token = CancelToken();
    _cleanupToken = token;

    try {
      final CleanupOperation operation = await widget.controller
          .runRetentionCleanup(cancelToken: token);
      if (!mounted) {
        return;
      }

      final ValueNotifier<OperationProgressData> progress =
          ValueNotifier<OperationProgressData>(
            OperationProgressData.fromCleanup(operation, title: '保留清理'),
          );

      operations.trackCleanupOperation(
        operation,
        onSettled: (OperationJob settled) {
          progress.value = OperationProgressData.fromJob(
            settled,
            title: '保留清理',
          );
          final String error = (settled.errorMessage ?? '').trim();
          messenger.showSnackBar(
            SnackBar(
              content: Text(error.isEmpty ? '清理任务已完成' : '清理任务失败：$error'),
            ),
          );
        },
      );

      await showOperationProgressSheet(
        context,
        progress: progress,
        onCancel: () async {
          final OperationJob updated = await operations.cancelCleanup(
            operation.id,
          );
          progress.value = OperationProgressData.fromJob(
            updated,
            title: '保留清理',
          );
        },
      );

      if (mounted) {
        await widget.controller.refresh(silent: true);
      }
    } on ApiCancelledException {
      messenger.showSnackBar(const SnackBar(content: Text('清理请求已取消')));
    } catch (error) {
      messenger.showSnackBar(SnackBar(content: Text(apiErrorMessage(error))));
    } finally {
      if (identical(_cleanupToken, token)) {
        _cleanupToken = null;
      }
      if (mounted) {
        setState(() {
          _runningCleanup = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('存储管理')),
      body: ListenableBuilder(
        listenable: widget.controller,
        builder: (BuildContext context, _) {
          final settings = widget.controller.settings;
          final recovery = widget.controller.recoveryOverview;
          final storage = recovery?.storage;

          return RefreshIndicator(
            onRefresh: () => widget.controller.refresh(),
            child: ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.all(16),
              children: <Widget>[
                if (widget.controller.isLoading && !widget.controller.hasData)
                  const SkeletonCard(height: 220)
                else if (widget.controller.errorMessage != null &&
                    !widget.controller.hasData)
                  AppErrorCard(
                    message: widget.controller.errorMessage!,
                    onRetry: () {
                      widget.controller.refresh();
                    },
                  )
                else ...<Widget>[
                  if (storage != null)
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: <Widget>[
                          const Text(
                            '存储守护',
                            style: TextStyle(
                              color: Color(0xFF0F172A),
                              fontSize: 18,
                              fontWeight: FontWeight.w800,
                            ),
                          ),
                          const SizedBox(height: 16),
                          _StorageRow(
                            label: '状态',
                            value: storage.isEnabled ? '已启用' : '未启用',
                          ),
                          _StorageRow(
                            label: '检查结果',
                            value: storage.hasEnoughSpace ? '空间充足' : '空间不足',
                          ),
                          _StorageRow(
                            label: '检查路径',
                            value: storage.checkedPath.isEmpty
                                ? '--'
                                : storage.checkedPath,
                          ),
                          _StorageRow(
                            label: '可用空间',
                            value: formatBytes(storage.availableBytes),
                          ),
                          _StorageRow(
                            label: '最低要求',
                            value: formatBytes(storage.requiredBytes),
                          ),
                          _StorageRow(
                            label: '后端信息',
                            value: storage.message.isEmpty
                                ? '--'
                                : storage.message,
                          ),
                        ],
                      ),
                    ),
                  if (settings != null) ...<Widget>[
                    const SizedBox(height: 12),
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: <Widget>[
                          const Text(
                            '保留清理',
                            style: TextStyle(
                              color: Color(0xFF0F172A),
                              fontSize: 18,
                              fontWeight: FontWeight.w800,
                            ),
                          ),
                          const SizedBox(height: 16),
                          _StorageRow(
                            label: '开关',
                            value: settings.enableRetentionCleanup
                                ? '开启'
                                : '关闭',
                          ),
                          _StorageRow(
                            label: '保留天数',
                            value: '${settings.retentionDays} 天',
                          ),
                          _StorageRow(
                            label: '删除文件',
                            value: settings.retentionDeleteFiles ? '是' : '否',
                          ),
                          _StorageRow(
                            label: '文件条件',
                            value: settings.retentionVideoFileCondition,
                          ),
                          const SizedBox(height: 12),
                          FilledButton.tonalIcon(
                            onPressed: _runningCleanup ? null : _runCleanup,
                            icon: const Icon(Icons.cleaning_services_rounded),
                            label: Text(_runningCleanup ? '提交中...' : '立即执行清理'),
                          ),
                        ],
                      ),
                    ),
                  ],
                  const SizedBox(height: 12),
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        const Text(
                          '恢复队列',
                          style: TextStyle(
                            color: Color(0xFF0F172A),
                            fontSize: 18,
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        const SizedBox(height: 16),
                        _StorageRow(
                          label: '待恢复直播间',
                          value: '${recovery?.liveRooms.length ?? 0}',
                        ),
                        _StorageRow(
                          label: '待补完录像',
                          value: '${recovery?.finalizations.length ?? 0}',
                        ),
                        const SizedBox(height: 12),
                        FilledButton.tonalIcon(
                          onPressed: () {
                            Navigator.of(context).push(
                              MaterialPageRoute<void>(
                                builder: (_) => MediaBrowserPage(
                                  controller: MediaBrowserController(
                                    mediaRepository:
                                        widget.dependencies.mediaRepository,
                                  ),
                                  operationsController:
                                      widget.dependencies.operationsController,
                                ),
                              ),
                            );
                          },
                          icon: const Icon(Icons.folder_open_rounded),
                          label: const Text('打开文件浏览器'),
                        ),
                      ],
                    ),
                  ),
                  if ((recovery?.liveRooms.isEmpty ?? true) &&
                      (recovery?.finalizations.isEmpty ?? true))
                    const Padding(
                      padding: EdgeInsets.only(top: 12),
                      child: AppEmptyState(
                        title: '暂无恢复项',
                        description: '当前没有需要人工关注的恢复队列。',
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

class _StorageRow extends StatelessWidget {
  const _StorageRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.only(bottom: 12),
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
