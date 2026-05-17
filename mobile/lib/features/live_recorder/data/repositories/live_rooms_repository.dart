import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class LiveRoomsRepository {
  const LiveRoomsRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<List<LiveRoom>> listRooms() async {
    final response = await _apiClient.getJson('/api/live-rooms') as List<dynamic>;
    return response
        .map((dynamic item) => LiveRoom.fromJson(item as Map<String, dynamic>))
        .toList(growable: false);
  }

  Future<LiveRoom> getRoom(String roomId) async {
    final response = await _apiClient.getJson('/api/live-rooms/$roomId') as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }

  Future<LiveRoom> refreshRoom(String roomId) async {
    final response = await _apiClient.postJson('/api/live-rooms/$roomId/refresh') as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }

  Future<LiveRoom> setRoomEnabled({
    required String roomId,
    required bool isEnabled,
  }) async {
    final response = await _apiClient.putJson(
      '/api/live-rooms/$roomId/enabled',
      body: <String, dynamic>{'isEnabled': isEnabled},
    ) as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }

  Future<LiveRoom> createRoom({
    required String url,
    int? platformOverride,
  }) async {
    final response = await _apiClient.postJson(
      '/api/live-rooms',
      body: <String, dynamic>{
        'url': url,
        if (platformOverride case final int value) 'platformOverride': value,
      },
    ) as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }

  Future<LiveRoom> updateMetadata({
    required String roomId,
    required Map<String, dynamic> payload,
  }) async {
    final response = await _apiClient.putJson(
      '/api/live-rooms/$roomId/metadata',
      body: payload,
    ) as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }

  Future<LiveRoom> updateSettings({
    required String roomId,
    required Map<String, dynamic> payload,
  }) async {
    final response = await _apiClient.putJson(
      '/api/live-rooms/$roomId/settings',
      body: payload,
    ) as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }
}
