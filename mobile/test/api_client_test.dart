import 'dart:async';
import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/core/network/api_exception.dart';
import 'package:live_recorder_mobile/core/network/cancel_token.dart';

void main() {
  group('ApiClient', () {
    test('injects bearer token into request headers', () async {
      final client = ApiClient(
        baseUrl: 'https://example.com',
        tokenProvider: () => 'token-123',
        onUnauthorized: () async {},
        client: _FakeHttpClient((http.BaseRequest request) async {
          expect(request.headers['Authorization'], 'Bearer token-123');
          return _jsonResponse(<String, dynamic>{'ok': true});
        }),
      );

      final response =
          await client.getJson('/api/test') as Map<String, dynamic>;

      expect(response['ok'], isTrue);
    });

    test('preserves backend subpath when building request URLs', () async {
      final client = ApiClient(
        baseUrl: 'https://example.com/live-recorder',
        tokenProvider: () => null,
        onUnauthorized: () async {},
        client: _FakeHttpClient((http.BaseRequest request) async {
          expect(
            request.url.toString(),
            'https://example.com/live-recorder/api/test',
          );
          return _jsonResponse(<String, dynamic>{'ok': true});
        }),
      );

      await client.getJson('/api/test');
    });

    test('triggers unauthorized callback on 401 response', () async {
      var unauthorizedCalled = false;

      final client = ApiClient(
        baseUrl: 'https://example.com',
        tokenProvider: () => null,
        onUnauthorized: () async {
          unauthorizedCalled = true;
        },
        client: _FakeHttpClient((http.BaseRequest request) async {
          return _jsonResponse(<String, dynamic>{
            'message': 'unauthorized',
          }, statusCode: 401);
        }),
      );

      await expectLater(
        client.getJson('/api/test'),
        throwsA(
          isA<ApiException>().having(
            (ApiException error) => error.message,
            'message',
            'unauthorized',
          ),
        ),
      );

      expect(unauthorizedCalled, isTrue);
    });

    test(
      'tags http failures with the ApiExceptionKind.http discriminator',
      () async {
        final client = ApiClient(
          baseUrl: 'https://example.com',
          tokenProvider: () => null,
          onUnauthorized: () async {},
          client: _FakeHttpClient((http.BaseRequest request) async {
            return _jsonResponse(<String, dynamic>{}, statusCode: 500);
          }),
        );

        await expectLater(
          client.getJson('/api/test'),
          throwsA(
            isA<ApiException>()
                .having(
                  (ApiException error) => error.kind,
                  'kind',
                  ApiExceptionKind.http,
                )
                .having(
                  (ApiException error) => error.statusCode,
                  'statusCode',
                  500,
                ),
          ),
        );
      },
    );

    test('exports a 30 second default request budget', () {
      expect(ApiClient.defaultRequestTimeout, const Duration(seconds: 30));
    });

    test('default timeout produces an ApiTimeoutException', () async {
      final client = ApiClient(
        baseUrl: 'https://example.com',
        tokenProvider: () => null,
        onUnauthorized: () async {},
        requestTimeout: const Duration(milliseconds: 40),
        client: _FakeHttpClient((http.BaseRequest request) {
          // Never completes: simulates a hung backend with no cancel token.
          return Completer<http.StreamedResponse>().future;
        }),
      );

      await expectLater(
        client.getJson('/api/test'),
        throwsA(
          isA<ApiTimeoutException>()
              .having(
                (ApiTimeoutException error) => error.isTimeout,
                'isTimeout',
                isTrue,
              )
              .having(
                (ApiTimeoutException error) => error.message,
                'message',
                '请求超时，请稍后重试',
              ),
        ),
      );
    });

    test('per request timeout option overrides the client default', () async {
      final client = ApiClient(
        baseUrl: 'https://example.com',
        tokenProvider: () => null,
        onUnauthorized: () async {},
        requestTimeout: const Duration(minutes: 5),
        client: _FakeHttpClient((http.BaseRequest request) {
          return Completer<http.StreamedResponse>().future;
        }),
      );

      await expectLater(
        client.getJson(
          '/api/test',
          options: const ApiRequestOptions(timeout: Duration(milliseconds: 30)),
        ),
        throwsA(isA<ApiTimeoutException>()),
      );
    });

    test(
      'a CancelToken aborts an in-flight request with ApiCancelledException',
      () async {
        final cancelToken = CancelToken();
        var dedicatedClientClosed = false;

        final client = ApiClient(
          baseUrl: 'https://example.com',
          tokenProvider: () => null,
          onUnauthorized: () async {},
          // Cancellable requests never touch the shared client: they build a
          // dedicated one, which is what gets closed to abort the socket.
          clientFactory: () => _FakeHttpClient(
            (http.BaseRequest request) =>
                Completer<http.StreamedResponse>().future,
            onClose: () => dedicatedClientClosed = true,
          ),
        );

        final Future<dynamic> pending = client.getJson(
          '/api/test',
          options: ApiRequestOptions(cancelToken: cancelToken),
        );

        await Future<void>.delayed(const Duration(milliseconds: 10));
        cancelToken.cancel();

        await expectLater(
          pending,
          throwsA(
            isA<ApiCancelledException>().having(
              (ApiCancelledException error) => error.isCancelled,
              'isCancelled',
              isTrue,
            ),
          ),
        );
        expect(cancelToken.isCancelled, isTrue);
        expect(dedicatedClientClosed, isTrue);
      },
    );

    test('cancel is idempotent and throwIfCancelled is immediate', () async {
      final cancelToken = CancelToken();

      expect(cancelToken.isCancelled, isFalse);
      cancelToken.throwIfCancelled();
      cancelToken.cancel();
      cancelToken.cancel();

      expect(cancelToken.isCancelled, isTrue);
      await cancelToken.whenCancelled;
      expect(
        () => cancelToken.throwIfCancelled(),
        throwsA(isA<ApiCancelledException>()),
      );
    });

    test(
      'an already cancelled token rejects the request without sending',
      () async {
        final cancelToken = CancelToken()..cancel();
        var sent = false;

        final client = ApiClient(
          baseUrl: 'https://example.com',
          tokenProvider: () => null,
          onUnauthorized: () async {},
          client: _FakeHttpClient((http.BaseRequest request) async {
            sent = true;
            return _jsonResponse(<String, dynamic>{'ok': true});
          }),
        );

        await expectLater(
          client.getJson(
            '/api/test',
            options: ApiRequestOptions(cancelToken: cancelToken),
          ),
          throwsA(isA<ApiCancelledException>()),
        );
        expect(sent, isFalse);
      },
    );
  });
}

class _FakeHttpClient extends http.BaseClient {
  _FakeHttpClient(this._handler, {this.onClose});

  final Future<http.StreamedResponse> Function(http.BaseRequest request)
  _handler;
  final void Function()? onClose;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) {
    return _handler(request);
  }

  @override
  void close() {
    onClose?.call();
    super.close();
  }
}

http.StreamedResponse _jsonResponse(
  Map<String, dynamic> body, {
  int statusCode = 200,
}) {
  final bytes = utf8.encode(jsonEncode(body));
  return http.StreamedResponse(
    Stream<List<int>>.value(bytes),
    statusCode,
    headers: const <String, String>{'content-type': 'application/json'},
  );
}
