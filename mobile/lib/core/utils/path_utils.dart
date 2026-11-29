String? deriveRelativeMediaPath({
  required String? outputRoot,
  required String? outputFilePath,
}) {
  final rawPath = outputFilePath?.trim();
  if (rawPath == null || rawPath.isEmpty) {
    return null;
  }

  final normalizedPath = rawPath.replaceAll('\\', '/');
  if (_containsUnsafeTraversal(normalizedPath)) {
    return null;
  }

  final root = outputRoot?.trim();
  if (root == null || root.isEmpty) {
    return normalizedPath;
  }

  final normalizedRoot = root
      .replaceAll('\\', '/')
      .replaceAll(RegExp(r'/+$'), '');
  final normalizedPathLower = normalizedPath.toLowerCase();
  final normalizedRootLower = normalizedRoot.toLowerCase();

  if (normalizedPathLower == normalizedRootLower) {
    return '';
  }

  if (normalizedPathLower.startsWith('$normalizedRootLower/')) {
    final relative = normalizedPath.substring(normalizedRoot.length + 1);
    return _containsUnsafeTraversal(relative) ? null : relative;
  }

  if (!normalizedPath.contains(':') && !normalizedPath.startsWith('/')) {
    return normalizedPath;
  }

  return null;
}

bool _containsUnsafeTraversal(String value) {
  return value.split('/').any((segment) => segment == '..');
}
