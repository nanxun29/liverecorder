import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class RecordingsRepository {
  const RecordingsRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<List<RecordTask>> listTasks({
    String? liveRoomId,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.getJson(
              '/api/record-tasks',
              queryParameters: <String, String>{
                if (liveRoomId != null && liveRoomId.isNotEmpty)
                  'liveRoomId': liveRoomId,
              },
              options: options,
            )
            as List<dynamic>;
    return response
        .map(
          (dynamic item) => RecordTask.fromJson(item as Map<String, dynamic>),
        )
        .toList(growable: false);
  }

  Future<RecordTaskDetail> getTaskDetail(
    String taskId, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.getJson('/api/record-tasks/$taskId', options: options)
            as Map<String, dynamic>;
    return RecordTaskDetail.fromJson(response);
  }

  Future<RecordTask> startRecording({
    required String liveRoomId,
    required String preferredQuality,
    required int outputFormat,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/record-tasks/start',
              body: <String, dynamic>{
                'liveRoomId': liveRoomId,
                'preferredQuality': preferredQuality,
                'outputFormat': outputFormat,
              },
              options: options,
            )
            as Map<String, dynamic>;
    return RecordTask.fromJson(response);
  }

  Future<RecordTask> stopTask(
    String taskId, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/record-tasks/$taskId/stop',
              options: options,
            )
            as Map<String, dynamic>;
    return RecordTask.fromJson(response);
  }

  Future<RecordPreviewTicket> createPreviewTicket(
    String taskId, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/record-tasks/$taskId/preview-ticket',
              options: options,
            )
            as Map<String, dynamic>;
    return RecordPreviewTicket.fromJson(response);
  }

  /// The backend answers 202 with an `OperationJob` for every long running task
  /// mutation below.
  Future<OperationJob> _submitOperation(
    String path, {
    Object? body,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(path, body: body, options: options)
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }

  Future<OperationJob> uploadTask(String taskId, {ApiRequestOptions? options}) {
    return _submitOperation(
      '/api/record-tasks/$taskId/upload',
      options: options,
    );
  }

  Future<OperationJob> retryTaskUpload(
    String taskId, {
    ApiRequestOptions? options,
  }) {
    return _submitOperation(
      '/api/record-tasks/$taskId/upload/retry',
      options: options,
    );
  }

  Future<OperationJob> retryAllUploads({ApiRequestOptions? options}) {
    return _submitOperation('/api/record-tasks/upload/retry', options: options);
  }

  Future<OperationJob> transcodeTask(
    String taskId, {
    ApiRequestOptions? options,
  }) {
    return _submitOperation(
      '/api/record-tasks/$taskId/transcode',
      options: options,
    );
  }

  Future<OperationJob> triggerSegmentCompleted(
    String taskId, {
    ApiRequestOptions? options,
  }) {
    return _submitOperation(
      '/api/record-tasks/$taskId/trigger-segment-completed',
      options: options,
    );
  }

  Future<OperationJob> deleteTasks(
    List<String> taskIds, {
    ApiRequestOptions? options,
  }) {
    return _submitOperation(
      '/api/record-tasks/delete',
      body: <String, dynamic>{'taskIds': taskIds},
      options: options,
    );
  }

  Future<OperationJob> deleteCompletedTasks({ApiRequestOptions? options}) {
    return _submitOperation(
      '/api/record-tasks/delete-completed',
      options: options,
    );
  }

  Future<OperationJob> deleteMissingFiles({ApiRequestOptions? options}) {
    return _submitOperation(
      '/api/record-tasks/delete-missing-files',
      options: options,
    );
  }

  Future<List<RecordSession>> listSessions({
    String? liveRoomId,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.getJson(
              '/api/record-sessions',
              queryParameters: <String, String>{
                if (liveRoomId != null && liveRoomId.isNotEmpty)
                  'liveRoomId': liveRoomId,
              },
              options: options,
            )
            as List<dynamic>;
    return response
        .map(
          (dynamic item) =>
              RecordSession.fromJson(item as Map<String, dynamic>),
        )
        .toList(growable: false);
  }

  Future<RecordSessionDetail> getSessionDetail(
    String sessionId, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.getJson(
              '/api/record-sessions/$sessionId',
              options: options,
            )
            as Map<String, dynamic>;
    return RecordSessionDetail.fromJson(response);
  }

  Future<RecordSession> stopSession(
    String sessionId, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/record-sessions/$sessionId/stop',
              options: options,
            )
            as Map<String, dynamic>;
    return RecordSession.fromJson(response);
  }

  Future<OperationJob> uploadSession(
    String sessionId, {
    ApiRequestOptions? options,
  }) {
    return _submitOperation(
      '/api/record-sessions/$sessionId/upload',
      options: options,
    );
  }
}
