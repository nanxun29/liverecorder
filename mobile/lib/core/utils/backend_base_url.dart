String normalizeBackendBaseUrl(String rawValue) {
  final trimmed = rawValue.trim();
  if (trimmed.isEmpty) {
    throw const FormatException('请输入后端地址');
  }

  final uri = Uri.tryParse(trimmed);
  if (uri == null ||
      !uri.hasScheme ||
      (uri.scheme != 'http' && uri.scheme != 'https') ||
      uri.host.isEmpty) {
    throw const FormatException('请输入以 http:// 或 https:// 开头的完整地址');
  }

  if (uri.query.isNotEmpty || uri.fragment.isNotEmpty) {
    throw const FormatException('后端地址不能包含查询参数或片段');
  }

  var normalizedPath = uri.path.replaceAll(RegExp(r'/+$'), '');
  if (normalizedPath == '/') {
    normalizedPath = '';
  }

  return uri.replace(path: normalizedPath).toString();
}

String? validateBackendBaseUrl(String rawValue) {
  try {
    normalizeBackendBaseUrl(rawValue);
    return null;
  } on FormatException catch (error) {
    return error.message;
  }
}
