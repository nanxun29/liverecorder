/// Discriminates why an API call failed so the UI can render distinct copy
/// (for example 超时 / 已取消 instead of a generic request error).
enum ApiExceptionKind { network, timeout, cancelled, http, unknown }

class ApiException implements Exception {
  const ApiException({
    required this.message,
    this.statusCode,
    this.detail,
    this.kind = ApiExceptionKind.unknown,
  });

  final String message;
  final int? statusCode;
  final String? detail;
  final ApiExceptionKind kind;

  bool get isCancelled => kind == ApiExceptionKind.cancelled;
  bool get isTimeout => kind == ApiExceptionKind.timeout;

  @override
  String toString() {
    final buffer = StringBuffer('ApiException(message: $message');
    if (statusCode != null) {
      buffer.write(', statusCode: $statusCode');
    }
    if (detail != null && detail!.isNotEmpty) {
      buffer.write(', detail: $detail');
    }
    if (kind != ApiExceptionKind.unknown) {
      buffer.write(', kind: ${kind.name}');
    }
    buffer.write(')');
    return buffer.toString();
  }
}

/// Thrown when the caller cancelled the request through a `CancelToken`.
class ApiCancelledException extends ApiException {
  const ApiCancelledException({super.message = '操作已取消', super.detail})
    : super(kind: ApiExceptionKind.cancelled);
}

/// Thrown when a request exceeds its timeout budget.
class ApiTimeoutException extends ApiException {
  const ApiTimeoutException({
    super.message = '请求超时，请稍后重试',
    super.statusCode,
    super.detail,
  }) : super(kind: ApiExceptionKind.timeout);
}

/// Returns user facing copy for any error raised by the network layer, keeping
/// 超时 / 已取消 visibly distinct from real backend failures.
String apiErrorMessage(Object error) {
  if (error is ApiCancelledException) {
    return error.message;
  }
  if (error is ApiTimeoutException) {
    return error.message;
  }
  if (error is ApiException) {
    return error.message;
  }
  return error.toString();
}
