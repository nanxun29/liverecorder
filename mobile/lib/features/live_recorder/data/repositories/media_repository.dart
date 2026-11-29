import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class MediaRepository {
  const MediaRepository(this._apiClient);

  final ApiClient _apiClient;

  /// Directory listing only. `GET /api/media/browser` no longer returns file
  /// metadata, so the request deliberately carries no metadata flag; call
  /// [getMetadata] per file when the details are actually needed.
  Future<MediaBrowserResponse> browse({
    String? path,
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.getJson(
              '/api/media/browser',
              queryParameters: <String, String>{
                if (path != null && path.isNotEmpty) 'path': path,
              },
              options: options,
            )
            as Map<String, dynamic>;
    return MediaBrowserResponse.fromJson(response);
  }

  Future<MediaFileMetadata> getMetadata(
    String relativePath, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.getJson(
              '/api/media/metadata',
              queryParameters: <String, String>{'path': relativePath},
              options: options,
            )
            as Map<String, dynamic>;
    return MediaFileMetadata.fromJson(response);
  }

  Uri buildFileUri({required String relativePath, bool download = false}) {
    return _apiClient.buildUri(
      '/api/media/file',
      queryParameters: <String, String>{
        'path': relativePath,
        if (download) 'download': 'true',
      },
    );
  }

  /// Now a cancellable background job instead of an inline ffmpeg run.
  Future<OperationJob> transcodeFile(
    String relativePath, {
    ApiRequestOptions? options,
  }) async {
    final response =
        await _apiClient.postJson(
              '/api/media/transcode-file',
              body: <String, dynamic>{'relativePath': relativePath},
              options: options,
            )
            as Map<String, dynamic>;
    return OperationJob.fromJson(response);
  }
}
