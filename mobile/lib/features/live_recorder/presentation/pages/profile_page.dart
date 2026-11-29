import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_dependencies.dart';
import 'package:live_recorder_mobile/app/app_scope.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/utils/formatters.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/mobile_header.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/detail_controllers.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/main_controllers.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/backend_settings_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/logs_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/media_browser_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/notification_settings_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/security_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/storage_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/system_summary_page.dart';

class ProfilePage extends StatefulWidget {
  const ProfilePage({
    super.key,
    required this.controller,
    required this.dependencies,
    required this.userInitials,
    required this.onOpenLogs,
  });

  final ProfileController controller;
  final AppDependencies dependencies;
  final String userInitials;
  final VoidCallback onOpenLogs;

  @override
  State<ProfilePage> createState() => _ProfilePageState();
}

class _ProfilePageState extends State<ProfilePage> {
  CancelToken? _logoutToken;

  @override
  void initState() {
    super.initState();
    if (!widget.controller.hasData) {
      widget.controller.refresh();
    }
  }

  @override
  void dispose() {
    _logoutToken?.cancel();
    super.dispose();
  }

  void _push(Widget page) {
    Navigator.of(context).push(MaterialPageRoute<void>(builder: (_) => page));
  }

  Future<void> _logout() async {
    final ScaffoldMessengerState messenger = ScaffoldMessenger.of(context);
    final CancelToken token = CancelToken();
    _logoutToken?.cancel();
    _logoutToken = token;

    try {
      await widget.dependencies.sessionController.logout(cancelToken: token);
    } on ApiCancelledException {
      messenger.showSnackBar(const SnackBar(content: Text('退出登录已取消')));
    } catch (error) {
      messenger.showSnackBar(SnackBar(content: Text(apiErrorMessage(error))));
    } finally {
      if (identical(_logoutToken, token)) {
        _logoutToken = null;
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final user = widget.dependencies.sessionController.user;
    final displayName = user?.displayName.isNotEmpty == true
        ? user!.displayName
        : user?.username ?? '--';
    final backendConfig = AppScope.backendConfigOf(context);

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
                eyebrow: '个人中心',
                title: '我的',
                userInitials: widget.userInitials,
                onNotificationsPressed: widget.onOpenLogs,
                onProfilePressed: () {},
              ),
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: 16),
                child: AppCard(
                  child: Row(
                    children: <Widget>[
                      CircleAvatar(
                        radius: 28,
                        backgroundColor: const Color(0xFFE0ECFF),
                        foregroundColor: const Color(0xFF2563EB),
                        child: Text(
                          widget.userInitials,
                          style: const TextStyle(
                            fontSize: 20,
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                      ),
                      const SizedBox(width: 16),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: <Widget>[
                            Text(
                              displayName,
                              style: const TextStyle(
                                color: Color(0xFF0F172A),
                                fontSize: 18,
                                fontWeight: FontWeight.w800,
                              ),
                            ),
                            const SizedBox(height: 6),
                            Text(
                              user?.username ?? '--',
                              style: const TextStyle(color: Color(0xFF64748B)),
                            ),
                            const SizedBox(height: 8),
                            Wrap(
                              spacing: 8,
                              runSpacing: 8,
                              children: <Widget>[
                                const _MetaChip(label: '角色 --'),
                                const _MetaChip(label: '环境 --'),
                                _MetaChip(
                                  label:
                                      '到期 ${formatDateTime(user?.expiresAt)}',
                                ),
                              ],
                            ),
                          ],
                        ),
                      ),
                    ],
                  ),
                ),
              ),
              const SizedBox(height: 16),
              if (widget.controller.isLoading && !widget.controller.hasData)
                const Padding(
                  padding: EdgeInsets.symmetric(horizontal: 16),
                  child: Column(
                    children: <Widget>[
                      SkeletonCard(height: 120),
                      SizedBox(height: 12),
                      SkeletonCard(height: 120),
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
              else
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 16),
                  child: AppCard(
                    child: Wrap(
                      spacing: 10,
                      runSpacing: 10,
                      children: <Widget>[
                        _MetaChip(
                          label:
                              '输出目录 ${valueOrDash(widget.controller.settings?.outputRoot)}',
                        ),
                        _MetaChip(
                          label:
                              '轮询 ${widget.controller.settings?.pollingIntervalSeconds ?? '--'} 秒',
                        ),
                        _MetaChip(
                          label:
                              '自动开录 ${widget.controller.settings?.autoStartRecordingOnLive == true ? '开启' : '关闭'}',
                        ),
                        _MetaChip(
                          label:
                              '存储守护 ${widget.controller.settings?.enableStorageGuard == true ? '开启' : '关闭'}',
                        ),
                      ],
                    ),
                  ),
                ),
              const SizedBox(height: 16),
              _EntryTile(
                icon: Icons.lock_outline_rounded,
                title: '账号安全',
                subtitle: '修改当前账号密码',
                onTap: () => _push(
                  SecurityPage(
                    sessionController: widget.dependencies.sessionController,
                  ),
                ),
              ),
              _EntryTile(
                icon: Icons.cloud_outlined,
                title: '连接设置',
                subtitle: '修改后端地址并切换当前环境',
                onTap: () => _push(
                  BackendSettingsPage(bootstrapController: backendConfig),
                ),
              ),
              _EntryTile(
                icon: Icons.notifications_outlined,
                title: '通知设置',
                subtitle: '邮件和 Webhook 通知开关',
                onTap: () => _push(
                  NotificationSettingsPage(
                    settingsRepository: widget.dependencies.settingsRepository,
                    initialSettings: widget.controller.settings,
                  ),
                ),
              ),
              _EntryTile(
                icon: Icons.storage_rounded,
                title: '存储管理',
                subtitle: '查看存储守护和保留清理状态',
                onTap: () => _push(
                  StoragePage(
                    controller: StorageController(
                      settingsRepository:
                          widget.dependencies.settingsRepository,
                      recoveryRepository:
                          widget.dependencies.recoveryRepository,
                    ),
                    dependencies: widget.dependencies,
                  ),
                ),
              ),
              _EntryTile(
                icon: Icons.receipt_long_rounded,
                title: '操作日志',
                subtitle: '真实系统日志筛选与查看',
                onTap: () => _push(
                  LogsPage(
                    controller: LogsController(
                      logsRepository: widget.dependencies.logsRepository,
                    ),
                  ),
                ),
              ),
              _EntryTile(
                icon: Icons.settings_outlined,
                title: '系统设置',
                subtitle: '当前系统配置摘要',
                onTap: () => _push(
                  SystemSummaryPage(
                    settingsRepository: widget.dependencies.settingsRepository,
                    initialSettings: widget.controller.settings,
                  ),
                ),
              ),
              _EntryTile(
                icon: Icons.folder_outlined,
                title: '文件浏览',
                subtitle: '通过真实 /api/media 接口浏览录制目录',
                onTap: () => _push(
                  MediaBrowserPage(
                    controller: MediaBrowserController(
                      mediaRepository: widget.dependencies.mediaRepository,
                    ),
                    operationsController:
                        widget.dependencies.operationsController,
                  ),
                ),
              ),
              const SizedBox(height: 16),
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: 16),
                child: FilledButton.tonalIcon(
                  onPressed: _logout,
                  icon: const Icon(Icons.logout_rounded),
                  label: const Text('退出登录'),
                ),
              ),
            ],
          ),
        );
      },
    );
  }
}

class _EntryTile extends StatelessWidget {
  const _EntryTile({
    required this.icon,
    required this.title,
    required this.subtitle,
    required this.onTap,
  });

  final IconData icon;
  final String title;
  final String subtitle;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
      child: AppCard(
        onTap: onTap,
        child: Row(
          children: <Widget>[
            Container(
              width: 44,
              height: 44,
              decoration: BoxDecoration(
                color: const Color(0xFFEFF6FF),
                borderRadius: BorderRadius.circular(16),
              ),
              child: Icon(icon, color: const Color(0xFF2563EB)),
            ),
            const SizedBox(width: 14),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: <Widget>[
                  Text(
                    title,
                    style: const TextStyle(
                      color: Color(0xFF0F172A),
                      fontWeight: FontWeight.w700,
                    ),
                  ),
                  const SizedBox(height: 4),
                  Text(
                    subtitle,
                    style: const TextStyle(color: Color(0xFF64748B)),
                  ),
                ],
              ),
            ),
            const Icon(Icons.chevron_right_rounded, color: Color(0xFF94A3B8)),
          ],
        ),
      ),
    );
  }
}

class _MetaChip extends StatelessWidget {
  const _MetaChip({required this.label});

  final String label;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
      decoration: BoxDecoration(
        color: const Color(0xFFF8FAFC),
        borderRadius: BorderRadius.circular(999),
      ),
      child: Text(
        label,
        style: const TextStyle(
          color: Color(0xFF475569),
          fontWeight: FontWeight.w600,
          fontSize: 12,
        ),
      ),
    );
  }
}
