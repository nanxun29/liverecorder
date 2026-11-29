import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/utils/status_labels.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/settings_repository.dart';

class SystemSummaryPage extends StatefulWidget {
  const SystemSummaryPage({
    super.key,
    required this.settingsRepository,
    required this.initialSettings,
  });

  final SettingsRepository settingsRepository;
  final SystemSettings? initialSettings;

  @override
  State<SystemSummaryPage> createState() => _SystemSummaryPageState();
}

class _SystemSummaryPageState extends State<SystemSummaryPage> {
  SystemSettings? _settings;
  bool _loading = true;
  String? _errorMessage;

  @override
  void initState() {
    super.initState();
    if (widget.initialSettings != null) {
      _settings = widget.initialSettings;
      _loading = false;
    } else {
      _load();
    }
  }

  Future<void> _load() async {
    setState(() {
      _loading = true;
      _errorMessage = null;
    });
    try {
      _settings = await widget.settingsRepository.getSettings();
    } on ApiException catch (error) {
      _errorMessage = error.message;
    } catch (error) {
      _errorMessage = error.toString();
    } finally {
      if (mounted) {
        setState(() {
          _loading = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final settings = _settings;
    return Scaffold(
      appBar: AppBar(title: const Text('系统设置')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: <Widget>[
          if (_loading)
            const SkeletonCard(height: 220)
          else if (_errorMessage != null && settings == null)
            AppErrorCard(
              message: _errorMessage!,
              onRetry: () {
                _load();
              },
            )
          else if (settings != null)
            AppCard(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: <Widget>[
                  const Text(
                    '当前配置摘要',
                    style: TextStyle(
                      color: Color(0xFF0F172A),
                      fontSize: 18,
                      fontWeight: FontWeight.w800,
                    ),
                  ),
                  const SizedBox(height: 16),
                  _SettingRow(
                    label: '输出目录',
                    value: settings.outputRoot.isEmpty
                        ? '--'
                        : settings.outputRoot,
                  ),
                  _SettingRow(
                    label: '全局轮询间隔',
                    value: '${settings.pollingIntervalSeconds} 秒',
                  ),
                  _SettingRow(
                    label: '自动开播录制',
                    value: settings.autoStartRecordingOnLive ? '开启' : '关闭',
                  ),
                  _SettingRow(
                    label: '存储守护',
                    value: settings.enableStorageGuard ? '开启' : '关闭',
                  ),
                  _SettingRow(
                    label: '低于阈值暂停',
                    value:
                        '${settings.pauseRecordingWhenFreeSpaceBelowMegabytes} MB',
                  ),
                  _SettingRow(
                    label: '高于阈值恢复',
                    value:
                        '${settings.resumeRecordingWhenFreeSpaceAboveMegabytes} MB',
                  ),
                  _SettingRow(
                    label: '保留清理',
                    value: settings.enableRetentionCleanup ? '开启' : '关闭',
                  ),
                  _SettingRow(
                    label: '保留天数',
                    value: '${settings.retentionDays} 天',
                  ),
                  _SettingRow(
                    label: '删除本地文件',
                    value: settings.retentionDeleteFiles ? '是' : '否',
                  ),
                  _SettingRow(
                    label: '视频文件条件',
                    value: settings.retentionVideoFileCondition,
                  ),
                  _SettingRow(
                    label: '保留任务状态',
                    value: settings.retentionTaskStatuses.isEmpty
                        ? '--'
                        : settings.retentionTaskStatuses
                              .map(taskStatusLabel)
                              .join(' / '),
                  ),
                ],
              ),
            ),
        ],
      ),
    );
  }
}

class _SettingRow extends StatelessWidget {
  const _SettingRow({required this.label, required this.value});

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
            width: 112,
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
