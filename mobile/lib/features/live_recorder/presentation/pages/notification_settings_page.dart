import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/settings_repository.dart';

class NotificationSettingsPage extends StatefulWidget {
  const NotificationSettingsPage({
    super.key,
    required this.settingsRepository,
    required this.initialSettings,
  });

  final SettingsRepository settingsRepository;
  final SystemSettings? initialSettings;

  @override
  State<NotificationSettingsPage> createState() =>
      _NotificationSettingsPageState();
}

class _NotificationSettingsPageState extends State<NotificationSettingsPage> {
  final TextEditingController _emailToController = TextEditingController();
  final TextEditingController _webhookUrlController = TextEditingController();
  final TextEditingController _webhookTimeoutController =
      TextEditingController();

  SystemSettings? _settings;
  bool _loading = true;
  bool _saving = false;
  String? _errorMessage;
  bool _enableEmailNotification = false;
  bool _notifyOnLiveStarted = false;
  bool _notifyOnException = false;
  bool _enableWebhookNotification = false;
  bool _notifyWebhookOnLiveStarted = false;
  bool _notifyWebhookOnException = false;
  CancelToken? _activeToken;

  @override
  void initState() {
    super.initState();
    if (widget.initialSettings != null) {
      _applySettings(widget.initialSettings!);
      _loading = false;
    } else {
      _load();
    }
  }

  @override
  void dispose() {
    _activeToken?.cancel();
    _emailToController.dispose();
    _webhookUrlController.dispose();
    _webhookTimeoutController.dispose();
    super.dispose();
  }

  Future<void> _load() async {
    final CancelToken token = CancelToken();
    _activeToken?.cancel();
    _activeToken = token;

    setState(() {
      _loading = true;
      _errorMessage = null;
    });

    try {
      final settings = await widget.settingsRepository.getSettings(
        options: ApiRequestOptions(cancelToken: token),
      );
      _applySettings(settings);
    } on ApiCancelledException {
      // Cancelled on dispose or superseded by a newer load.
    } catch (error) {
      if (mounted) {
        setState(() {
          _errorMessage = apiErrorMessage(error);
        });
      }
    } finally {
      if (identical(_activeToken, token)) {
        _activeToken = null;
        if (mounted) {
          setState(() {
            _loading = false;
          });
        }
      }
    }
  }

  void _applySettings(SystemSettings settings) {
    _settings = settings.copy();
    _enableEmailNotification = settings.enableEmailNotification;
    _emailToController.text = settings.emailToAddresses;
    _notifyOnLiveStarted = settings.notifyOnLiveStarted;
    _notifyOnException = settings.notifyOnException;
    _enableWebhookNotification = settings.enableWebhookNotification;
    _webhookUrlController.text = settings.webhookUrl;
    _webhookTimeoutController.text = '${settings.webhookTimeoutSeconds}';
    _notifyWebhookOnLiveStarted = settings.notifyWebhookOnLiveStarted;
    _notifyWebhookOnException = settings.notifyWebhookOnException;
  }

  Future<void> _save() async {
    final settings = _settings?.copy();
    if (settings == null) {
      return;
    }

    settings.updateNotificationSettings(
      enableEmailNotification: _enableEmailNotification,
      emailToAddresses: _emailToController.text.trim(),
      notifyOnLiveStarted: _notifyOnLiveStarted,
      notifyOnException: _notifyOnException,
      enableWebhookNotification: _enableWebhookNotification,
      webhookUrl: _webhookUrlController.text.trim(),
      webhookTimeoutSeconds:
          int.tryParse(_webhookTimeoutController.text.trim()) ?? 0,
      notifyWebhookOnLiveStarted: _notifyWebhookOnLiveStarted,
      notifyWebhookOnException: _notifyWebhookOnException,
    );

    final CancelToken token = CancelToken();
    _activeToken?.cancel();
    _activeToken = token;

    setState(() {
      _saving = true;
      _errorMessage = null;
    });

    try {
      final saved = await widget.settingsRepository.updateSettings(
        settings,
        options: ApiRequestOptions(cancelToken: token),
      );
      _applySettings(saved);
      if (!mounted) {
        return;
      }
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(const SnackBar(content: Text('通知设置已保存。')));
    } on ApiCancelledException {
      if (mounted) {
        setState(() {
          _errorMessage = '保存已取消。';
        });
      }
    } catch (error) {
      if (mounted) {
        setState(() {
          _errorMessage = apiErrorMessage(error);
        });
      }
    } finally {
      if (identical(_activeToken, token)) {
        _activeToken = null;
        if (mounted) {
          setState(() {
            _saving = false;
          });
        }
      }
    }
  }

  void _cancelSubmit() {
    _activeToken?.cancel();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('通知设置')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: <Widget>[
          if (_loading)
            const SkeletonCard(height: 220)
          else if (_errorMessage != null && _settings == null)
            AppErrorCard(
              message: _errorMessage!,
              onRetry: () {
                _load();
              },
            )
          else ...<Widget>[
            Card(
              child: Padding(
                padding: const EdgeInsets.all(18),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: <Widget>[
                    const Text(
                      '邮件通知',
                      style: TextStyle(
                        color: Color(0xFF0F172A),
                        fontSize: 18,
                        fontWeight: FontWeight.w800,
                      ),
                    ),
                    const SizedBox(height: 12),
                    SwitchListTile(
                      contentPadding: EdgeInsets.zero,
                      value: _enableEmailNotification,
                      onChanged: (bool value) =>
                          setState(() => _enableEmailNotification = value),
                      title: const Text('启用邮件通知'),
                    ),
                    TextField(
                      controller: _emailToController,
                      decoration: const InputDecoration(
                        labelText: '收件人地址（逗号分隔）',
                      ),
                    ),
                    const SizedBox(height: 12),
                    SwitchListTile(
                      contentPadding: EdgeInsets.zero,
                      value: _notifyOnLiveStarted,
                      onChanged: (bool value) =>
                          setState(() => _notifyOnLiveStarted = value),
                      title: const Text('开播时通知'),
                    ),
                    SwitchListTile(
                      contentPadding: EdgeInsets.zero,
                      value: _notifyOnException,
                      onChanged: (bool value) =>
                          setState(() => _notifyOnException = value),
                      title: const Text('异常时通知'),
                    ),
                  ],
                ),
              ),
            ),
            const SizedBox(height: 12),
            Card(
              child: Padding(
                padding: const EdgeInsets.all(18),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: <Widget>[
                    const Text(
                      'Webhook 通知',
                      style: TextStyle(
                        color: Color(0xFF0F172A),
                        fontSize: 18,
                        fontWeight: FontWeight.w800,
                      ),
                    ),
                    const SizedBox(height: 12),
                    SwitchListTile(
                      contentPadding: EdgeInsets.zero,
                      value: _enableWebhookNotification,
                      onChanged: (bool value) =>
                          setState(() => _enableWebhookNotification = value),
                      title: const Text('启用 Webhook 通知'),
                    ),
                    TextField(
                      controller: _webhookUrlController,
                      decoration: const InputDecoration(
                        labelText: 'Webhook URL',
                      ),
                    ),
                    const SizedBox(height: 12),
                    TextField(
                      controller: _webhookTimeoutController,
                      keyboardType: TextInputType.number,
                      decoration: const InputDecoration(labelText: '超时时间（秒）'),
                    ),
                    const SizedBox(height: 12),
                    SwitchListTile(
                      contentPadding: EdgeInsets.zero,
                      value: _notifyWebhookOnLiveStarted,
                      onChanged: (bool value) =>
                          setState(() => _notifyWebhookOnLiveStarted = value),
                      title: const Text('开播时回调'),
                    ),
                    SwitchListTile(
                      contentPadding: EdgeInsets.zero,
                      value: _notifyWebhookOnException,
                      onChanged: (bool value) =>
                          setState(() => _notifyWebhookOnException = value),
                      title: const Text('异常时回调'),
                    ),
                  ],
                ),
              ),
            ),
            if (_errorMessage != null) ...<Widget>[
              const SizedBox(height: 12),
              Text(
                _errorMessage!,
                style: const TextStyle(color: Color(0xFFDC2626), height: 1.5),
              ),
            ],
            const SizedBox(height: 16),
            FilledButton(
              onPressed: _saving ? null : _save,
              child: _saving
                  ? const SizedBox(
                      width: 18,
                      height: 18,
                      child: CircularProgressIndicator(strokeWidth: 2),
                    )
                  : const Text('保存设置'),
            ),
            if (_saving)
              Align(
                alignment: Alignment.centerRight,
                child: TextButton.icon(
                  onPressed: _cancelSubmit,
                  icon: const Icon(Icons.close_rounded, size: 16),
                  label: const Text('取消'),
                ),
              ),
          ],
        ],
      ),
    );
  }
}
