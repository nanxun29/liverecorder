import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

/// Talks to the cancellable backend operation endpoints.
class OperationsRepository {
  const OperationsRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<List<OperationJob>> listActive({
    int take = 50,
    ApiRequestOptions? options,
  }) async {
    final response = await _apiClient.getJson(
      '/api/operations',
      queryParameters: <String, String>{'active': 'true', 'take': '$take'},
      options: options,
    );

    final dynamic items = response is Map<String, dynamic>
        ? response['items']
        : response;
    if (items is! List) {
      return const <OperationJob>[];
    }

    return items
        .whereType<Map<String, dynamic>>()
        .map(OperationJob.fromJson)
        .toList(growable: false);
  }

  Future<OperationJob> getById(String id, {ApiRequestOptions? options}) async {
    final response =
        await _apiClient.getJson('/api/operations/$id', options: options)
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }

  Future<OperationJob> cancel(String id, {ApiRequestOptions? options}) async {
    final response =
        await _apiClient.postJson(
              '/api/operations/$id/cancel',
              options: options,
            )
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }

  /// Cancels a job living in the legacy cleanup queue.
  Future<OperationJob> cancelCleanup(
    String id, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/cleanup-operations/$id/cancel',
              options: options,
            )
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }
}
