import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class SettingsRepository {
  const SettingsRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<SystemSettings> getSettings() async {
    final response = await _apiClient.getJson('/api/settings') as Map<String, dynamic>;
    return SystemSettings.fromJson(response);
  }

  Future<SystemSettings> updateSettings(SystemSettings settings) async {
    final response = await _apiClient.putJson(
      '/api/settings',
      body: settings.toJson(),
    ) as Map<String, dynamic>;
    return SystemSettings.fromJson(response);
  }

  Future<CleanupOperation> runRetentionCleanup() async {
    final response = await _apiClient.postJson('/api/settings/retention/run-now') as Map<String, dynamic>;
    return CleanupOperation.fromJson(response);
  }
}

