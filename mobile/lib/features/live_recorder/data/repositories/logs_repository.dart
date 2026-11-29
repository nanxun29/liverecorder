import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class LogsRepository {
  const LogsRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<List<SystemLog>> listLogs({
    String? liveRoomId,
    String? recordSessionId,
    String? recordTaskId,
    int? level,
    String? content,
    int take = 200,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.getJson(
              '/api/logs',
              queryParameters: <String, String>{
                if (liveRoomId != null && liveRoomId.isNotEmpty)
                  'liveRoomId': liveRoomId,
                if (recordSessionId != null && recordSessionId.isNotEmpty)
                  'recordSessionId': recordSessionId,
                if (recordTaskId != null && recordTaskId.isNotEmpty)
                  'recordTaskId': recordTaskId,
                if (level != null) 'level': '$level',
                if (content != null && content.trim().isNotEmpty)
                  'content': content.trim(),
                'take': '$take',
              },
              options: options,
            )
            as List<dynamic>;

    return response
        .map((dynamic item) => SystemLog.fromJson(item as Map<String, dynamic>))
        .toList(growable: false);
  }
}
