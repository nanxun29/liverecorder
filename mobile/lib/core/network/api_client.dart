import 'dart:async';
import 'dart:convert';

import 'package:http/http.dart' as http;

import 'api_exception.dart';
import 'cancel_token.dart';

typedef TokenProvider = String? Function();
typedef UnauthorizedCallback = Future<void> Function();

/// Per-request knobs. Both fields are optional so every existing call site keeps
/// compiling unchanged.
class ApiRequestOptions {
  const ApiRequestOptions({this.timeout, this.cancelToken});

  final Duration? timeout;
  final CancelToken? cancelToken;
}

class ApiClient {
  ApiClient({
    required String baseUrl,
    required TokenProvider tokenProvider,
    required UnauthorizedCallback onUnauthorized,
    http.Client? client,
    http.Client Function()? clientFactory,
    Duration requestTimeout = ApiClient.defaultRequestTimeout,
  }) : _baseUri = Uri.parse(baseUrl),
       _tokenProvider = tokenProvider,
       _onUnauthorized = onUnauthorized,
       _client = client ?? http.Client(),
       _clientFactory = clientFactory,
       _requestTimeout = requestTimeout;

  /// Default budget for a single HTTP round trip. Every request is bounded so a
  /// hung backend can never pin an `isLoading` flag forever.
  static const Duration defaultRequestTimeout = Duration(seconds: 30);

  final Uri _baseUri;
  final TokenProvider _tokenProvider;
  final UnauthorizedCallback _onUnauthorized;

  /// Shared client. It is never closed by a cancellation, only by [dispose].
  final http.Client _client;

  /// Seam used to build the dedicated client of a cancellable request. Tests
  /// inject fakes through this hook.
  final http.Client Function()? _clientFactory;

  final Duration _requestTimeout;

  Uri buildUri(String path, {Map<String, String>? queryParameters}) {
    if (path.startsWith('http://') || path.startsWith('https://')) {
      return Uri.parse(path);
    }

    final normalizedPath = path.startsWith('/') ? path.substring(1) : path;
    final basePath = _baseUri.path == '/'
        ? ''
        : _baseUri.path.replaceAll(RegExp(r'/+$'), '');
    final resolvedPath = basePath.isEmpty
        ? '/$normalizedPath'
        : '$basePath/$normalizedPath';
    final resolved = _baseUri.replace(path: resolvedPath);
    if (queryParameters == null || queryParameters.isEmpty) {
      return resolved;
    }

    return resolved.replace(
      queryParameters: <String, String>{
        ...resolved.queryParameters,
        ...queryParameters,
      },
    );
  }

  Future<dynamic> getJson(
    String path, {
    Map<String, String>? queryParameters,
    ApiRequestOptions? options,
  }) {
    return _sendJsonRequest(
      'GET',
      path,
      queryParameters: queryParameters,
      options: options,
    );
  }

  Future<dynamic> postJson(
    String path, {
    Object? body,
    Map<String, String>? queryParameters,
    ApiRequestOptions? options,
  }) {
    return _sendJsonRequest(
      'POST',
      path,
      body: body,
      queryParameters: queryParameters,
      options: options,
    );
  }

  Future<dynamic> putJson(
    String path, {
    Object? body,
    Map<String, String>? queryParameters,
    ApiRequestOptions? options,
  }) {
    return _sendJsonRequest(
      'PUT',
      path,
      body: body,
      queryParameters: queryParameters,
      options: options,
    );
  }

  Future<dynamic> deleteJson(
    String path, {
    Object? body,
    Map<String, String>? queryParameters,
    ApiRequestOptions? options,
  }) {
    return _sendJsonRequest(
      'DELETE',
      path,
      body: body,
      queryParameters: queryParameters,
      options: options,
    );
  }

  Future<dynamic> _sendJsonRequest(
    String method,
    String path, {
    Object? body,
    Map<String, String>? queryParameters,
    ApiRequestOptions? options,
  }) async {
    final cancelToken = options?.cancelToken;
    final timeout = options?.timeout ?? _requestTimeout;
    cancelToken?.throwIfCancelled();

    final uri = buildUri(path, queryParameters: queryParameters);
    final request = http.Request(method, uri);
    request.headers.addAll(_buildHeaders());

    if (body != null) {
      request.body = jsonEncode(body);
    }

    // A cancellable request gets its own client so closing it aborts the socket
    // without touching the shared default client.
    final bool usesDedicatedClient = cancelToken != null;
    final http.Client effectiveClient = usesDedicatedClient
        ? (_clientFactory?.call() ?? http.Client())
        : _client;

    if (usesDedicatedClient) {
      unawaited(
        cancelToken.whenCancelled.then<void>((void _) {
          _closeQuietly(effectiveClient);
        }),
      );
    }

    final http.Response response;
    try {
      final streamedResponse = await _bounded<http.StreamedResponse>(
        effectiveClient.send(request),
        timeout: timeout,
        cancelToken: cancelToken,
      );
      response = await _bounded<http.Response>(
        http.Response.fromStream(streamedResponse),
        timeout: timeout,
        cancelToken: cancelToken,
      );
    } on ApiException {
      rethrow;
    } on TimeoutException {
      throw const ApiTimeoutException();
    } on Exception catch (error) {
      throw ApiException(
        message: '无法连接后端服务',
        detail: error.toString(),
        kind: ApiExceptionKind.network,
      );
    } finally {
      if (usesDedicatedClient) {
        _closeQuietly(effectiveClient);
      }
    }

    return _decodeJsonResponse(response);
  }

  /// Bounds [future] by [timeout] and, when [cancelToken] is supplied, by the
  /// token itself. The socket is aborted by the caller through the dedicated
  /// client, this only races the completion.
  Future<T> _bounded<T>(
    Future<T> future, {
    required Duration timeout,
    CancelToken? cancelToken,
  }) async {
    Future<T> guarded = future;
    if (cancelToken != null) {
      guarded = Future.any<T>(<Future<T>>[
        future,
        cancelToken.whenCancelled.then<T>(
          (void _) => throw const ApiCancelledException(),
        ),
      ]);
    }

    try {
      return await guarded.timeout(timeout);
    } on TimeoutException {
      throw ApiTimeoutException(detail: '请求超过 ${timeout.inMilliseconds} 毫秒未完成');
    }
  }

  void _closeQuietly(http.Client client) {
    try {
      client.close();
    } catch (_) {
      // Closing an already closed client must never mask the real outcome.
    }
  }

  Future<void> postEmpty(
    String path, {
    Object? body,
    ApiRequestOptions? options,
  }) async {
    await postJson(path, body: body, options: options);
  }

  Map<String, String> _buildHeaders() {
    final headers = <String, String>{
      'Content-Type': 'application/json',
      'Accept': 'application/json',
    };
    final token = _tokenProvider()?.trim();
    if (token != null && token.isNotEmpty) {
      headers['Authorization'] = 'Bearer $token';
    }
    return headers;
  }

  dynamic _decodeJsonResponse(http.Response response) {
    if (response.statusCode == 401) {
      _onUnauthorized();
    }

    final bodyText = utf8.decode(response.bodyBytes);
    final jsonBody = bodyText.trim().isEmpty ? null : jsonDecode(bodyText);

    if (response.statusCode >= 200 && response.statusCode < 300) {
      return jsonBody;
    }

    throw ApiException(
      message: _resolveErrorMessage(response.statusCode, jsonBody),
      statusCode: response.statusCode,
      detail: jsonBody is Map<String, dynamic>
          ? (jsonBody['detail'] ?? jsonBody['error'])?.toString()
          : null,
      kind: ApiExceptionKind.http,
    );
  }

  String _resolveErrorMessage(int statusCode, dynamic body) {
    if (body is Map<String, dynamic>) {
      final candidate =
          <dynamic>[
            body['message'],
            body['title'],
            body['detail'],
            body['error'],
          ].firstWhere(
            (value) => value is String && value.trim().isNotEmpty,
            orElse: () => null,
          );
      if (candidate is String) {
        return candidate;
      }
    } else if (body is String && body.trim().isNotEmpty) {
      return body;
    }

    switch (statusCode) {
      case 400:
        return '请求参数有误，请检查后重试';
      case 401:
        return '登录状态已失效，请重新登录';
      case 403:
        return '当前没有权限执行该操作';
      case 404:
        return '请求的接口不存在';
      case 409:
        return '请求发生冲突，请刷新后重试';
      case 422:
        return '提交的数据格式不正确，请检查后重试';
      case 500:
        return '后端服务发生内部错误';
      case 502:
      case 503:
      case 504:
        return '后端服务暂时不可用，请稍后重试';
      default:
        return '请求失败，请稍后重试';
    }
  }

  void dispose() {
    _client.close();
  }
}
