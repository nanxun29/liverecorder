import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class RecoveryRepository {
  const RecoveryRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<RecoveryOverview> getOverview({ApiRequestOptions? options}) async {
    final response =
        await _apiClient.getJson('/api/recovery', options: options)
            as Map<String, dynamic>;
    return RecoveryOverview.fromJson(response);
  }

  /// Still synchronous: the backend answers with a [RecoveryActionResult].
  Future<RecoveryActionResult> retryLiveRoom(
    String roomId, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/recovery/live-rooms/$roomId/retry',
              options: options,
            )
            as Map<String, dynamic>;
    return RecoveryActionResult.fromJson(response);
  }

  /// Now a cancellable background job.
  Future<OperationJob> retryAllLiveRooms({ApiRequestOptions? options}) async {
    final response =
        await _apiClient.postJson(
              '/api/recovery/live-rooms/retry-all',
              options: options,
            )
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }

  /// Now a cancellable background job.
  Future<OperationJob> resumeFinalization(
    String taskId, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/recovery/finalizations/$taskId/resume',
              options: options,
            )
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }

  /// Now a cancellable background job.
  Future<OperationJob> resumeAllFinalizations({
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/recovery/finalizations/resume-all',
              options: options,
            )
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }

  /// Now a cancellable background job.
  Future<OperationJob> repairRecordingFailure(
    String taskId, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/recovery/recording-failures/$taskId/repair',
              options: options,
            )
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }
}
