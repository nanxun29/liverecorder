import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class MediaRepository {
  const MediaRepository(this._apiClient);

  final ApiClient _apiClient;

  Future<MediaBrowserResponse> browse({String? path}) async {
    final response = await _apiClient.getJson(
      '/api/media/browser',
      queryParameters: <String, String>{
        if (path != null && path.isNotEmpty) 'path': path,
      },
    ) as Map<String, dynamic>;
    return MediaBrowserResponse.fromJson(response);
  }

  Uri buildFileUri({
    required String relativePath,
    bool download = false,
  }) {
    return _apiClient.buildUri(
      '/api/media/file',
      queryParameters: <String, String>{
        'path': relativePath,
        if (download) 'download': 'true',
      },
    );
  }

  Future<String> transcodeFile(String relativePath) async {
    final response = await _apiClient.postJson(
      '/api/media/transcode-file',
      body: <String, dynamic>{'relativePath': relativePath},
    ) as Map<String, dynamic>;
    return response['message']?.toString() ?? '转码任务已提交';
  }
}
