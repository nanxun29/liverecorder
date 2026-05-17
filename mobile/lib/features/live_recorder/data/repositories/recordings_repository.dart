import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class RecordingsRepository {
  const RecordingsRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<List<RecordTask>> listTasks({String? liveRoomId}) async {
    final response = await _apiClient.getJson(
      '/api/record-tasks',
      queryParameters: <String, String>{
        if (liveRoomId != null && liveRoomId.isNotEmpty) 'liveRoomId': liveRoomId,
      },
    ) as List<dynamic>;
    return response
        .map((dynamic item) => RecordTask.fromJson(item as Map<String, dynamic>))
        .toList(growable: false);
  }

  Future<RecordTaskDetail> getTaskDetail(String taskId) async {
    final response = await _apiClient.getJson('/api/record-tasks/$taskId') as Map<String, dynamic>;
    return RecordTaskDetail.fromJson(response);
  }

  Future<RecordTask> startRecording({
    required String liveRoomId,
    required String preferredQuality,
    required int outputFormat,
  }) async {
    final response = await _apiClient.postJson(
      '/api/record-tasks/start',
      body: <String, dynamic>{
        'liveRoomId': liveRoomId,
        'preferredQuality': preferredQuality,
        'outputFormat': outputFormat,
      },
    ) as Map<String, dynamic>;
    return RecordTask.fromJson(response);
  }

  Future<RecordTask> stopTask(String taskId) async {
    final response = await _apiClient.postJson('/api/record-tasks/$taskId/stop') as Map<String, dynamic>;
    return RecordTask.fromJson(response);
  }

  Future<RecordPreviewTicket> createPreviewTicket(String taskId) async {
    final response = await _apiClient.postJson('/api/record-tasks/$taskId/preview-ticket') as Map<String, dynamic>;
    return RecordPreviewTicket.fromJson(response);
  }

  Future<void> uploadTask(String taskId) {
    return _apiClient.postEmpty('/api/record-tasks/$taskId/upload');
  }

  Future<List<RecordSession>> listSessions({String? liveRoomId}) async {
    final response = await _apiClient.getJson(
      '/api/record-sessions',
      queryParameters: <String, String>{
        if (liveRoomId != null && liveRoomId.isNotEmpty) 'liveRoomId': liveRoomId,
      },
    ) as List<dynamic>;
    return response
        .map((dynamic item) => RecordSession.fromJson(item as Map<String, dynamic>))
        .toList(growable: false);
  }

  Future<RecordSessionDetail> getSessionDetail(String sessionId) async {
    final response = await _apiClient.getJson('/api/record-sessions/$sessionId') as Map<String, dynamic>;
    return RecordSessionDetail.fromJson(response);
  }

  Future<RecordSession> stopSession(String sessionId) async {
    final response = await _apiClient.postJson('/api/record-sessions/$sessionId/stop') as Map<String, dynamic>;
    return RecordSession.fromJson(response);
  }

  Future<void> uploadSession(String sessionId) {
    return _apiClient.postEmpty('/api/record-sessions/$sessionId/upload');
  }
}

