import 'package:live_recorder_mobile/core/utils/formatters.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

String formatStorageHealthLabel(StorageGuardStatus? storage) {
  if (storage == null) {
    return '暂无集群数据';
  }

  if (!storage.isEnabled) {
    return '存储守护未启用';
  }

  final mappedMessage = _mapStorageMessage(storage.message);
  if (mappedMessage != null) {
    return mappedMessage;
  }

  return storage.hasEnoughSpace ? '空间充足' : '空间不足';
}

String formatStorageUsageLabel(StorageGuardStatus? storage) {
  if (storage == null) {
    return '--';
  }

  final hasAvailableBytes = storage.availableBytes > 0;
  final hasRequiredBytes = storage.requiredBytes > 0;
  if (hasAvailableBytes || hasRequiredBytes) {
    final availableLabel = hasAvailableBytes
        ? formatBytes(storage.availableBytes)
        : '--';
    final requiredLabel = hasRequiredBytes
        ? formatBytes(storage.requiredBytes)
        : '--';
    return '可用 $availableLabel / 需保留 $requiredLabel';
  }

  return _mapStorageMessage(storage.message) ?? '--';
}

String? _mapStorageMessage(String rawMessage) {
  final normalized = rawMessage.trim().toLowerCase();
  if (normalized.isEmpty) {
    return null;
  }

  if (normalized == 'storage is available' ||
      normalized.contains('enough space')) {
    return '空间充足';
  }

  if (normalized.contains('insufficient') ||
      normalized.contains('not enough') ||
      normalized.contains('low disk') ||
      normalized.contains('space is low')) {
    return '空间不足';
  }

  if (normalized.contains('disabled')) {
    return '存储守护未启用';
  }

  return null;
}
