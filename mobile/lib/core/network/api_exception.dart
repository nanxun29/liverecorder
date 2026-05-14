class ApiException implements Exception {
  const ApiException({
    required this.message,
    this.statusCode,
    this.detail,
  });

  final String message;
  final int? statusCode;
  final String? detail;

  @override
  String toString() {
    final buffer = StringBuffer('ApiException(message: $message');
    if (statusCode != null) {
      buffer.write(', statusCode: $statusCode');
    }
    if (detail != null && detail!.isNotEmpty) {
      buffer.write(', detail: $detail');
    }
    buffer.write(')');
    return buffer.toString();
  }
}

