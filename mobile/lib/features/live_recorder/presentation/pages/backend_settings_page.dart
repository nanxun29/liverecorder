import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_bootstrap_controller.dart';
import 'package:live_recorder_mobile/core/utils/backend_base_url.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/widgets/backend_address_form_card.dart';

class BackendSettingsPage extends StatefulWidget {
  const BackendSettingsPage({
    super.key,
    required this.bootstrapController,
  });

  final BackendConfigHandle bootstrapController;

  @override
  State<BackendSettingsPage> createState() => _BackendSettingsPageState();
}

class _BackendSettingsPageState extends State<BackendSettingsPage> {
  late final TextEditingController _controller = TextEditingController(
    text: widget.bootstrapController.backendBaseUrl ?? widget.bootstrapController.seedBaseUrl,
  );

  bool _submitting = false;
  String? _errorText;

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    FocusScope.of(context).unfocus();
    final validationMessage = validateBackendBaseUrl(_controller.text);
    if (validationMessage != null) {
      setState(() {
        _errorText = validationMessage;
      });
      return;
    }

    final normalizedValue = normalizeBackendBaseUrl(_controller.text);
    if (normalizedValue == widget.bootstrapController.backendBaseUrl) {
      Navigator.of(context).pop();
      return;
    }

    final confirmed = await showDialog<bool>(
          context: context,
          builder: (BuildContext context) {
            return AlertDialog(
              title: const Text('切换后端地址'),
              content: const Text(
                '修改后端地址后，当前登录状态会被清空，并返回登录页重新连接。是否继续？',
              ),
              actions: <Widget>[
                TextButton(
                  onPressed: () => Navigator.of(context).pop(false),
                  child: const Text('取消'),
                ),
                FilledButton(
                  onPressed: () => Navigator.of(context).pop(true),
                  child: const Text('确认切换'),
                ),
              ],
            );
          },
        ) ??
        false;
    if (!confirmed) {
      return;
    }

    setState(() {
      _submitting = true;
      _errorText = null;
    });

    try {
      final changed = await widget.bootstrapController.updateBackendBaseUrl(normalizedValue);
      if (!mounted) {
        return;
      }
      if (!changed) {
        Navigator.of(context).pop();
        return;
      }
      Navigator.of(context).popUntil((Route<dynamic> route) => route.isFirst);
    } on FormatException catch (error) {
      setState(() {
        _errorText = error.message;
      });
    } catch (error) {
      setState(() {
        _errorText = '保存后端地址失败：$error';
      });
    } finally {
      if (mounted) {
        setState(() {
          _submitting = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final currentBaseUrl = widget.bootstrapController.backendBaseUrl ?? '--';
    return Scaffold(
      appBar: AppBar(
        title: const Text('连接设置'),
      ),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: <Widget>[
          Container(
            padding: const EdgeInsets.all(16),
            decoration: BoxDecoration(
              color: Colors.white,
              borderRadius: BorderRadius.circular(24),
              border: Border.all(color: const Color(0xFFE2E8F0)),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: <Widget>[
                const Text(
                  '当前后端地址',
                  style: TextStyle(
                    color: Color(0xFF0F172A),
                    fontWeight: FontWeight.w700,
                  ),
                ),
                const SizedBox(height: 10),
                SelectableText(
                  currentBaseUrl,
                  style: const TextStyle(
                    color: Color(0xFF2563EB),
                    fontWeight: FontWeight.w600,
                  ),
                ),
              ],
            ),
          ),
          const SizedBox(height: 12),
          BackendAddressFormCard(
            title: '修改后端地址',
            description: '你可以在这里切换到新的 LiveRecorder 后端环境。地址保存成功后，应用会自动清空当前登录态并返回登录页。',
            note: '此操作不会修改后端接口，只会切换移动端请求的基础地址。',
            controller: _controller,
            actionLabel: '保存并切换',
            onSubmit: _submit,
            isSubmitting: _submitting,
            errorText: _errorText,
            onFieldSubmitted: (_) => _submit(),
          ),
        ],
      ),
    );
  }
}
