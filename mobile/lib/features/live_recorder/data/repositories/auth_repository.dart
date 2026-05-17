import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class AuthRepository {
  const AuthRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<LoginResponse> login({
    required String username,
    required String password,
  }) async {
    final response = await _apiClient.postJson(
      '/api/auth/login',
      body: <String, dynamic>{
        'username': username,
        'password': password,
      },
    );
    return LoginResponse.fromJson(response as Map<String, dynamic>);
  }

  Future<void> logout() {
    return _apiClient.postEmpty('/api/auth/logout');
  }

  Future<void> changePassword({
    required String currentPassword,
    required String newPassword,
  }) {
    return _apiClient.postEmpty(
      '/api/auth/change-password',
      body: <String, dynamic>{
        'currentPassword': currentPassword,
        'newPassword': newPassword,
      },
    );
  }
}

