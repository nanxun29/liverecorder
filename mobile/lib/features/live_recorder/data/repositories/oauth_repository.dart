import 'dart:convert';

import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';

/// Public SSO information returned by `GET /auth/oauth/provider`.
class OAuthProviderInfo {
  const OAuthProviderInfo({
    required this.enabled,
    required this.displayName,
    required this.misconfigured,
    required this.misconfiguredReason,
    required this.allowLocalPasswordLogin,
    required this.deviceFlowEnabled,
  });

  final bool enabled;
  final String displayName;
  final bool misconfigured;
  final String? misconfiguredReason;
  final bool allowLocalPasswordLogin;
  final bool deviceFlowEnabled;

  factory OAuthProviderInfo.fromJson(Map<String, dynamic> json) {
    return OAuthProviderInfo(
      enabled: json['enabled'] == true,
      displayName: (json['displayName'] as String?)?.trim().isNotEmpty == true
          ? (json['displayName'] as String).trim()
          : '单点登录',
      misconfigured: json['misconfigured'] == true,
      misconfiguredReason: json['misconfiguredReason'] as String?,
      allowLocalPasswordLogin: json['allowLocalPasswordLogin'] != false,
      deviceFlowEnabled: json['deviceFlowEnabled'] == true,
    );
  }
}

/// Device-code authorization session (`POST /auth/oauth/device/start`).
class OAuthDeviceAuthorization {
  const OAuthDeviceAuthorization({
    required this.userCode,
    required this.verificationUri,
    required this.intervalSeconds,
    required this.expiresAt,
    required this.providerDriven,
  });

  final String userCode;
  final String verificationUri;
  final int intervalSeconds;
  final DateTime? expiresAt;
  final bool providerDriven;

  factory OAuthDeviceAuthorization.fromJson(Map<String, dynamic> json) {
    return OAuthDeviceAuthorization(
      userCode: (json['userCode'] as String?) ?? '',
      verificationUri: (json['verificationUri'] as String?) ?? '',
      intervalSeconds: (json['intervalSeconds'] as num?)?.toInt() ?? 5,
      expiresAt: json['expiresAt'] is String
          ? DateTime.tryParse(json['expiresAt'] as String)
          : null,
      providerDriven: json['providerDriven'] == true,
    );
  }
}

/// One poll result of the device flow. [session] is only set once [status] is `succeeded`.
class OAuthDevicePollResult {
  const OAuthDevicePollResult({
    required this.status,
    this.message,
    this.session,
  });

  final String status;
  final String? message;
  final Map<String, dynamic>? session;

  bool get isPending => status == 'pending' || status == 'slowDown';
  bool get isSucceeded => status == 'succeeded';
  bool get isFailed => status == 'denied' || status == 'expired';

  factory OAuthDevicePollResult.fromJson(Map<String, dynamic> json) {
    return OAuthDevicePollResult(
      status: (json['status'] as String?) ?? 'pending',
      message: json['message'] as String?,
      session: json['session'] is Map<String, dynamic>
          ? json['session'] as Map<String, dynamic>
          : null,
    );
  }
}

/// Mobile SSO client: provider discovery plus the RFC 8628 device-code flow. The app never talks to
/// the identity provider directly — the backend drives the exchange and returns a normal session.
class OAuthRepository {
  const OAuthRepository({required ApiClient apiClient})
    : _apiClient = apiClient;

  final ApiClient _apiClient;

  Future<OAuthProviderInfo?> getProvider({ApiRequestOptions? options}) async {
    try {
      final data = await _apiClient.getJson(
        '/api/auth/oauth/provider',
        options: options,
      );
      if (data is Map<String, dynamic>) {
        return OAuthProviderInfo.fromJson(data);
      }

      return null;
    } on ApiException {
      // SSO is optional: an endpoint failure must not break the login page.
      return null;
    }
  }

  Future<OAuthDeviceAuthorization> startDeviceAuthorization({
    ApiRequestOptions? options,
  }) async {
    final data = await _apiClient.postJson(
      '/api/auth/oauth/device/start',
      options: options,
    );
    if (data is! Map<String, dynamic>) {
      throw const ApiException(message: '设备码登录返回数据无效');
    }

    return OAuthDeviceAuthorization.fromJson(data);
  }

  Future<OAuthDevicePollResult> pollDeviceAuthorization(
    String userCode, {
    ApiRequestOptions? options,
  }) async {
    final data = await _apiClient.postJson(
      '/api/auth/oauth/device/poll',
      body: <String, dynamic>{'userCode': userCode},
      options: options,
    );
    if (data is! Map<String, dynamic>) {
      throw const ApiException(message: '设备码轮询返回数据无效');
    }

    return OAuthDevicePollResult.fromJson(data);
  }

  /// Extracts the session payload (`token` / `expiresAt` / `user`) from a polling result.
  static Map<String, dynamic>? decodeSession(OAuthDevicePollResult result) {
    final session = result.session;
    if (session == null) {
      return null;
    }

    // The backend returns the LoginResponse shape; keep it as-is for the session controller.
    return jsonDecode(jsonEncode(session)) as Map<String, dynamic>;
  }
}
