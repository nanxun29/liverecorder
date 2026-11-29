import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:live_recorder_mobile/core/network/api_client.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/repositories/oauth_repository.dart';

void main() {
  group('OAuthRepository', () {
    test('loads the public provider info without a session', () async {
      final client = ApiClient(
        baseUrl: 'https://example.com/live-recorder',
        tokenProvider: () => 'token-123',
        onUnauthorized: () async {},
        client: _FakeHttpClient((http.BaseRequest request) async {
          expect(request.method, 'GET');
          expect(
            request.url.toString(),
            'https://example.com/live-recorder/api/auth/oauth/provider',
          );
          return _jsonResponse(<String, dynamic>{
            'enabled': true,
            'displayName': 'Keycloak',
            'misconfigured': false,
            'misconfiguredReason': null,
            'allowLocalPasswordLogin': false,
            'deviceFlowEnabled': true,
            'autoRedirect': false,
          });
        }),
      );

      final provider = await OAuthRepository(apiClient: client).getProvider();

      expect(provider, isNotNull);
      expect(provider!.enabled, isTrue);
      expect(provider.displayName, 'Keycloak');
      expect(provider.allowLocalPasswordLogin, isFalse);
      expect(provider.deviceFlowEnabled, isTrue);
      expect(provider.misconfigured, isFalse);
    });

    test(
      'an unavailable provider endpoint returns null instead of throwing',
      () async {
        final client = ApiClient(
          baseUrl: 'https://example.com',
          tokenProvider: () => null,
          onUnauthorized: () async {},
          client: _FakeHttpClient((http.BaseRequest request) async {
            return _jsonResponse(<String, dynamic>{
              'message': '未配置',
            }, statusCode: 503);
          }),
        );

        expect(await OAuthRepository(apiClient: client).getProvider(), isNull);
      },
    );

    test('starts the device authorization without a body', () async {
      final client = ApiClient(
        baseUrl: 'https://example.com',
        tokenProvider: () => null,
        onUnauthorized: () async {},
        client: _FakeHttpClient((http.BaseRequest request) async {
          expect(request.method, 'POST');
          expect(request.url.path, '/api/auth/oauth/device/start');
          expect((request as http.Request).body, isEmpty);
          return _jsonResponse(<String, dynamic>{
            'userCode': 'ABCD-1234',
            'verificationUri': 'https://example.com/auth/device?code=ABCD-1234',
            'intervalSeconds': 3,
            'expiresAt': '2026-01-01T00:05:00Z',
            'providerDriven': false,
          });
        }),
      );

      final authorization = await OAuthRepository(
        apiClient: client,
      ).startDeviceAuthorization();

      expect(authorization.userCode, 'ABCD-1234');
      expect(
        authorization.verificationUri,
        'https://example.com/auth/device?code=ABCD-1234',
      );
      expect(authorization.intervalSeconds, 3);
      expect(authorization.expiresAt, isNotNull);
      expect(authorization.providerDriven, isFalse);
    });

    test('polls with the user code and decodes the session payload', () async {
      final client = ApiClient(
        baseUrl: 'https://example.com',
        tokenProvider: () => null,
        onUnauthorized: () async {},
        client: _FakeHttpClient((http.BaseRequest request) async {
          expect(request.url.path, '/api/auth/oauth/device/poll');
          final body =
              jsonDecode((request as http.Request).body)
                  as Map<String, dynamic>;
          expect(body['userCode'], 'ABCD-1234');
          return _jsonResponse(<String, dynamic>{
            'status': 'succeeded',
            'message': null,
            'session': <String, dynamic>{
              'token': 'sso-token',
              'expiresAt': '2026-01-01T01:00:00Z',
              'user': <String, dynamic>{
                'userId': 'u-1',
                'username': 'alice',
                'displayName': 'Alice',
              },
            },
          });
        }),
      );

      final repository = OAuthRepository(apiClient: client);
      final result = await repository.pollDeviceAuthorization('ABCD-1234');

      expect(result.isSucceeded, isTrue);
      expect(result.isPending, isFalse);
      expect(result.isFailed, isFalse);

      final Map<String, dynamic>? session = OAuthRepository.decodeSession(
        result,
      );
      expect(session, isNotNull);
      expect(session!['token'], 'sso-token');
      expect((session['user'] as Map<String, dynamic>)['username'], 'alice');
    });

    test('maps pending, slowDown, denied and expired statuses', () async {
      Future<OAuthDevicePollResult> pollWith(String status) async {
        final client = ApiClient(
          baseUrl: 'https://example.com',
          tokenProvider: () => null,
          onUnauthorized: () async {},
          client: _FakeHttpClient((http.BaseRequest request) async {
            return _jsonResponse(<String, dynamic>{
              'status': status,
              'message': 'm-$status',
            });
          }),
        );
        return OAuthRepository(
          apiClient: client,
        ).pollDeviceAuthorization('code');
      }

      expect((await pollWith('pending')).isPending, isTrue);
      expect((await pollWith('slowDown')).isPending, isTrue);
      expect((await pollWith('denied')).isFailed, isTrue);
      expect((await pollWith('expired')).isFailed, isTrue);
      expect((await pollWith('pending')).message, 'm-pending');
      expect(OAuthRepository.decodeSession(await pollWith('pending')), isNull);
    });
  });
}

class _FakeHttpClient extends http.BaseClient {
  _FakeHttpClient(this._handler);

  final Future<http.StreamedResponse> Function(http.BaseRequest request)
  _handler;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) {
    return _handler(request);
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
