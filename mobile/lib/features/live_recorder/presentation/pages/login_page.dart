import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/oauth_repository.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/app_session_controller.dart';

class LoginPage extends StatefulWidget {
  const LoginPage({super.key, required this.sessionController});

  final AppSessionController sessionController;

  @override
  State<LoginPage> createState() => _LoginPageState();
}

class _LoginPageState extends State<LoginPage> {
  final TextEditingController _usernameController = TextEditingController();
  final TextEditingController _passwordController = TextEditingController();
  bool _submitting = false;
  String? _errorMessage;
  CancelToken? _token;

  OAuthProviderInfo? _provider;
  bool _providerLoading = true;
  CancelToken? _providerToken;
  bool _oauthBusy = false;
  CancelToken? _oauthToken;
  OAuthDeviceAuthorization? _authorization;

  @override
  void initState() {
    super.initState();
    _loadProvider();
  }

  @override
  void dispose() {
    _token?.cancel();
    _providerToken?.cancel();
    _oauthToken?.cancel();
    _usernameController.dispose();
    _passwordController.dispose();
    super.dispose();
  }

  Future<void> _loadProvider() async {
    final CancelToken token = CancelToken();
    _providerToken?.cancel();
    _providerToken = token;

    final OAuthProviderInfo? provider = await widget.sessionController
        .loadOAuthProvider(cancelToken: token);
    if (!mounted) {
      return;
    }
    setState(() {
      _provider = provider;
      _providerLoading = false;
    });
  }

  Future<void> _submit() async {
    FocusScope.of(context).unfocus();

    final CancelToken token = CancelToken();
    _token?.cancel();
    _token = token;

    setState(() {
      _submitting = true;
      _errorMessage = null;
    });

    try {
      await widget.sessionController.login(
        username: _usernameController.text.trim(),
        password: _passwordController.text,
        cancelToken: token,
      );
    } on ApiCancelledException {
      _setError('登录已取消。');
    } catch (error) {
      _setError(apiErrorMessage(error));
    } finally {
      if (identical(_token, token)) {
        _token = null;
        if (mounted) {
          setState(() {
            _submitting = false;
          });
        }
      }
    }
  }

  Future<void> _startOAuth() async {
    FocusScope.of(context).unfocus();

    final CancelToken token = CancelToken();
    _oauthToken?.cancel();
    _oauthToken = token;

    setState(() {
      _oauthBusy = true;
      _authorization = null;
      _errorMessage = null;
    });

    try {
      await widget.sessionController.loginWithOAuth(
        cancelToken: token,
        onAuthorization: (OAuthDeviceAuthorization authorization) {
          if (!mounted) {
            return;
          }
          setState(() {
            _authorization = authorization;
          });
        },
      );
    } on ApiCancelledException {
      _setError('已取消单点登录。');
    } catch (error) {
      _setError(apiErrorMessage(error));
    } finally {
      if (identical(_oauthToken, token)) {
        _oauthToken = null;
        if (mounted) {
          setState(() {
            _oauthBusy = false;
            _authorization = null;
          });
        }
      }
    }
  }

  void _cancelSubmit() {
    _token?.cancel();
  }

  void _cancelOAuth() {
    _oauthToken?.cancel();
  }

  void _setError(String message) {
    if (!mounted) {
      return;
    }
    setState(() {
      _errorMessage = message;
    });
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      body: SafeArea(
        child: LayoutBuilder(
          builder: (BuildContext context, BoxConstraints constraints) {
            return Center(
              child: SingleChildScrollView(
                padding: const EdgeInsets.all(24),
                child: ConstrainedBox(
                  constraints: BoxConstraints(
                    maxWidth: constraints.maxWidth >= 700 ? 420 : 480,
                  ),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: <Widget>[
                      const _BrandHeader(),
                      const SizedBox(height: 16),
                      _buildForm(),
                    ],
                  ),
                ),
              ),
            );
          },
        ),
      ),
    );
  }

  Widget _buildForm() {
    final OAuthProviderInfo? provider = _provider;
    final bool ssoEnabled = provider?.enabled == true;
    final bool ssoUsable =
        ssoEnabled &&
        provider?.misconfigured == false &&
        provider?.deviceFlowEnabled == true;
    final bool allowLocalLogin = provider?.allowLocalPasswordLogin != false;

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(24),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: <Widget>[
            const Text(
              '登录',
              style: TextStyle(
                color: Color(0xFF0F172A),
                fontSize: 24,
                fontWeight: FontWeight.w800,
              ),
            ),
            if (_providerLoading) ...<Widget>[
              const SizedBox(height: 12),
              const Row(
                children: <Widget>[
                  SizedBox(
                    width: 14,
                    height: 14,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  ),
                  SizedBox(width: 10),
                  Text('正在检查单点登录…', style: TextStyle(color: Color(0xFF64748B))),
                ],
              ),
            ],
            if (ssoEnabled) ...<Widget>[
              const SizedBox(height: 18),
              if (provider?.misconfigured == true)
                _WarningBanner(
                  message: (provider?.misconfiguredReason ?? '').trim().isEmpty
                      ? '单点登录配置不完整，请联系管理员。'
                      : '单点登录配置不完整：${provider!.misconfiguredReason!.trim()}',
                ),
              if (provider?.deviceFlowEnabled != true)
                const _WarningBanner(message: '当前后端未开放设备码登录，请使用网页版登录。'),
              if (_authorization != null)
                _DeviceCodePanel(
                  authorization: _authorization!,
                  busy: _oauthBusy,
                  onCancel: _cancelOAuth,
                )
              else
                SizedBox(
                  width: double.infinity,
                  child: FilledButton.icon(
                    onPressed: (ssoUsable && !_oauthBusy) ? _startOAuth : null,
                    icon: _oauthBusy
                        ? const SizedBox(
                            width: 18,
                            height: 18,
                            child: CircularProgressIndicator(strokeWidth: 2),
                          )
                        : const Icon(Icons.verified_user_outlined),
                    label: Text(
                      _oauthBusy
                          ? '等待授权…'
                          : '使用 ${provider?.displayName ?? '单点登录'} 登录',
                    ),
                  ),
                ),
            ],
            if (ssoEnabled && allowLocalLogin) ...<Widget>[
              const SizedBox(height: 18),
              const Row(
                children: <Widget>[
                  Expanded(child: Divider()),
                  Padding(
                    padding: EdgeInsets.symmetric(horizontal: 10),
                    child: Text(
                      '或',
                      style: TextStyle(color: Color(0xFF94A3B8)),
                    ),
                  ),
                  Expanded(child: Divider()),
                ],
              ),
            ],
            if (allowLocalLogin) ...<Widget>[
              const SizedBox(height: 20),
              TextField(
                controller: _usernameController,
                decoration: const InputDecoration(
                  labelText: '用户名',
                  prefixIcon: Icon(Icons.person_outline_rounded),
                ),
              ),
              const SizedBox(height: 14),
              TextField(
                controller: _passwordController,
                obscureText: true,
                decoration: const InputDecoration(
                  labelText: '密码',
                  prefixIcon: Icon(Icons.lock_outline_rounded),
                ),
                onSubmitted: (_) => _submit(),
              ),
              if (_errorMessage != null) ...<Widget>[
                const SizedBox(height: 14),
                Text(
                  _errorMessage!,
                  style: const TextStyle(color: Color(0xFFDC2626), height: 1.5),
                ),
              ],
              const SizedBox(height: 18),
              SizedBox(
                width: double.infinity,
                child: FilledButton(
                  onPressed: _submitting ? null : _submit,
                  child: _submitting
                      ? const SizedBox(
                          width: 18,
                          height: 18,
                          child: CircularProgressIndicator(strokeWidth: 2),
                        )
                      : const Text('登录'),
                ),
              ),
              if (_submitting)
                Align(
                  alignment: Alignment.centerRight,
                  child: TextButton.icon(
                    onPressed: _cancelSubmit,
                    icon: const Icon(Icons.close_rounded, size: 16),
                    label: const Text('取消'),
                  ),
                ),
            ] else ...<Widget>[
              const SizedBox(height: 18),
              const Text(
                '该后端已关闭本地账号密码登录，请使用单点登录。',
                style: TextStyle(color: Color(0xFF64748B), height: 1.5),
              ),
              if (_errorMessage != null) ...<Widget>[
                const SizedBox(height: 14),
                Text(
                  _errorMessage!,
                  style: const TextStyle(color: Color(0xFFDC2626), height: 1.5),
                ),
              ],
            ],
          ],
        ),
      ),
    );
  }
}

/// Shows the device code prominently with a 取消 action that aborts polling.
class _DeviceCodePanel extends StatelessWidget {
  const _DeviceCodePanel({
    required this.authorization,
    required this.busy,
    required this.onCancel,
  });

  final OAuthDeviceAuthorization authorization;
  final bool busy;
  final VoidCallback onCancel;

  @override
  Widget build(BuildContext context) {
    return Container(
      width: double.infinity,
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: const Color(0xFFEFF6FF),
        borderRadius: BorderRadius.circular(16),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          const Text(
            '请在浏览器中完成授权',
            style: TextStyle(
              color: Color(0xFF1E3A8A),
              fontWeight: FontWeight.w700,
            ),
          ),
          const SizedBox(height: 10),
          SelectableText(
            authorization.userCode,
            style: const TextStyle(
              color: Color(0xFF1D4ED8),
              fontSize: 26,
              fontWeight: FontWeight.w800,
              letterSpacing: 2,
            ),
          ),
          const SizedBox(height: 10),
          if (authorization.verificationUri.trim().isNotEmpty)
            Text(
              authorization.verificationUri,
              style: const TextStyle(color: Color(0xFF475569), height: 1.4),
            ),
          const SizedBox(height: 6),
          const Text(
            '已自动打开授权页面，完成后本页会自动登录。',
            style: TextStyle(color: Color(0xFF64748B), height: 1.4),
          ),
          Align(
            alignment: Alignment.centerRight,
            child: TextButton.icon(
              onPressed: busy ? onCancel : null,
              icon: const Icon(Icons.close_rounded, size: 16),
              label: const Text('取消'),
            ),
          ),
        ],
      ),
    );
  }
}

class _WarningBanner extends StatelessWidget {
  const _WarningBanner({required this.message});

  final String message;

  @override
  Widget build(BuildContext context) {
    return Container(
      width: double.infinity,
      margin: const EdgeInsets.only(bottom: 12),
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: const Color(0xFFFFFBEB),
        borderRadius: BorderRadius.circular(14),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          const Icon(
            Icons.warning_amber_rounded,
            color: Color(0xFFB45309),
            size: 20,
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Text(
              message,
              style: const TextStyle(color: Color(0xFFB45309), height: 1.4),
            ),
          ),
        ],
      ),
    );
  }
}

class _BrandHeader extends StatelessWidget {
  const _BrandHeader();

  @override
  Widget build(BuildContext context) {
    return const Text(
      'LiveRecorder',
      textAlign: TextAlign.center,
      style: TextStyle(
        color: Color(0xFF2563EB),
        fontSize: 14,
        fontWeight: FontWeight.w700,
        letterSpacing: 0.4,
      ),
    );
  }
}
