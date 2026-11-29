import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class SettingsRepository {
  const SettingsRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<SystemSettings> getSettings({ApiRequestOptions? options}) async {
    final response =
        await _apiClient.getJson('/api/settings', options: options)
            as Map<String, dynamic>;
    return SystemSettings.fromJson(response);
  }

  Future<SystemSettings> updateSettings(
    SystemSettings settings, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.putJson(
              '/api/settings',
              body: settings.toJson(),
              options: options,
            )
            as Map<String, dynamic>;
    return SystemSettings.fromJson(response);
  }

  /// Still synchronous: returns the queued [CleanupOperation] rather than a job.
  Future<CleanupOperation> runRetentionCleanup({
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/settings/retention/run-now',
              options: options,
            )
            as Map<String, dynamic>;
    return CleanupOperation.fromJson(response);
  }

  /// Pushes the daily report as a cancellable background job.
  Future<OperationJob> pushDailyReport({ApiRequestOptions? options}) async {
    final response =
        await _apiClient.postJson('/api/reports/daily/push', options: options)
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }
}
