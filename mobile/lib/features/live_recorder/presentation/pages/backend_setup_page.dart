import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_bootstrap_controller.dart';
import 'package:live_recorder_mobile/core/utils/backend_base_url.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/widgets/backend_address_form_card.dart';

class BackendSetupPage extends StatefulWidget {
  const BackendSetupPage({
    super.key,
    required this.bootstrapController,
  });

  final BackendConfigHandle bootstrapController;

  @override
  State<BackendSetupPage> createState() => _BackendSetupPageState();
}

class _BackendSetupPageState extends State<BackendSetupPage> {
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

    setState(() {
      _submitting = true;
      _errorText = null;
    });

    try {
      await widget.bootstrapController.saveInitialBackendBaseUrl(_controller.text);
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
    return Scaffold(
      body: SafeArea(
        child: LayoutBuilder(
          builder: (BuildContext context, BoxConstraints constraints) {
            final isWide = constraints.maxWidth >= 900;
            return Padding(
              padding: const EdgeInsets.all(24),
              child: isWide
                  ? Row(
                      children: <Widget>[
                        Expanded(child: _buildHero()),
                        const SizedBox(width: 32),
                        SizedBox(
                          width: 460,
                          child: _buildForm(),
                        ),
                      ],
                    )
                  : ListView(
                      children: <Widget>[
                        _buildHero(),
                        const SizedBox(height: 24),
                        _buildForm(),
                      ],
                    ),
            );
          },
        ),
      ),
    );
  }

  Widget _buildHero() {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisAlignment: MainAxisAlignment.center,
      children: <Widget>[
        const Text(
          'LiveRecorder',
          style: TextStyle(
            color: Color(0xFF2563EB),
            fontSize: 14,
            fontWeight: FontWeight.w700,
          ),
        ),
        const SizedBox(height: 16),
        const Text(
          '首次进入先连接你的后端服务',
          style: TextStyle(
            color: Color(0xFF0F172A),
            fontSize: 38,
            fontWeight: FontWeight.w800,
            height: 1.08,
          ),
        ),
        const SizedBox(height: 16),
        const Text(
          '配置完成后，应用会继续使用现有登录、Token 和真实接口。以后也可以在“我的 > 连接设置”里随时修改后端地址。',
          style: TextStyle(
            color: Color(0xFF64748B),
            height: 1.6,
          ),
        ),
        const SizedBox(height: 24),
        Wrap(
          spacing: 12,
          runSpacing: 12,
          children: const <Widget>[
            _HeroChip(label: '真实接口接入'),
            _HeroChip(label: '保留现有认证'),
            _HeroChip(label: '支持子路径部署'),
          ],
        ),
      ],
    );
  }

  Widget _buildForm() {
    return BackendAddressFormCard(
      title: '配置后端地址',
      description: '请输入 LiveRecorder 后端的完整访问地址。保存后会进入登录流程，不会写入任何 mock 数据。',
      note: widget.bootstrapController.seedBaseUrl.isEmpty
          ? null
          : '已检测到启动参数中的默认地址，当前已为你预填，可直接修改后保存。',
      controller: _controller,
      actionLabel: '保存并继续',
      onSubmit: _submit,
      isSubmitting: _submitting,
      errorText: _errorText,
      onFieldSubmitted: (_) => _submit(),
    );
  }
}

class _HeroChip extends StatelessWidget {
  const _HeroChip({
    required this.label,
  });

  final String label;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: Colors.white,
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: const Color(0xFFE2E8F0)),
      ),
      child: Text(
        label,
        style: const TextStyle(
          color: Color(0xFF0F172A),
          fontWeight: FontWeight.w600,
        ),
      ),
    );
  }
}
