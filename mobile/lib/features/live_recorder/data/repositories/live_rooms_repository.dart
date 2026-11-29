import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class LiveRoomsRepository {
  const LiveRoomsRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<List<LiveRoom>> listRooms({ApiRequestOptions? options}) async {
    final response =
        await _apiClient.getJson('/api/live-rooms', options: options)
            as List<dynamic>;
    return response
        .map((dynamic item) => LiveRoom.fromJson(item as Map<String, dynamic>))
        .toList(growable: false);
  }

  Future<LiveRoom> getRoom(String roomId, {ApiRequestOptions? options}) async {
    final response =
        await _apiClient.getJson('/api/live-rooms/$roomId', options: options)
            as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }

  Future<LiveRoom> refreshRoom(
    String roomId, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/live-rooms/$roomId/refresh',
              options: options,
            )
            as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }

  Future<LiveRoom> setRoomEnabled({
    required String roomId,
    required bool isEnabled,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.putJson(
              '/api/live-rooms/$roomId/enabled',
              body: <String, dynamic>{'isEnabled': isEnabled},
              options: options,
            )
            as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }

  Future<LiveRoom> createRoom({
    required String url,
    int? platformOverride,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/live-rooms',
              body: <String, dynamic>{
                'url': url,
                if (platformOverride case final int value)
                  'platformOverride': value,
              },
              options: options,
            )
            as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }

  /// Imports live rooms. The backend now answers 202 with an `OperationJob`.
  Future<OperationJob> importRooms({
    required Object payload,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/live-rooms/import',
              body: payload,
              options: options,
            )
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }

  Future<LiveRoom> updateMetadata({
    required String roomId,
    required Map<String, dynamic> payload,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.putJson(
              '/api/live-rooms/$roomId/metadata',
              body: payload,
              options: options,
            )
            as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }

  Future<LiveRoom> updateSettings({
    required String roomId,
    required Map<String, dynamic> payload,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.putJson(
              '/api/live-rooms/$roomId/settings',
              body: payload,
              options: options,
            )
            as Map<String, dynamic>;
    return LiveRoom.fromJson(response);
  }
}
