import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class RecoveryRepository {
  const RecoveryRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<RecoveryOverview> getOverview() async {
    final response = await _apiClient.getJson('/api/recovery') as Map<String, dynamic>;
    return RecoveryOverview.fromJson(response);
  }

  Future<RecoveryActionResult> retryLiveRoom(String roomId) async {
    final response = await _apiClient.postJson('/api/recovery/live-rooms/$roomId/retry') as Map<String, dynamic>;
    return RecoveryActionResult.fromJson(response);
  }

  Future<RecoveryActionResult> retryAllLiveRooms() async {
    final response = await _apiClient.postJson('/api/recovery/live-rooms/retry-all') as Map<String, dynamic>;
    return RecoveryActionResult.fromJson(response);
  }

  Future<RecoveryActionResult> resumeFinalization(String taskId) async {
    final response = await _apiClient.postJson('/api/recovery/finalizations/$taskId/resume') as Map<String, dynamic>;
    return RecoveryActionResult.fromJson(response);
  }
}

