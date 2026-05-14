import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

Uri? resolveLiveRoomWatchUri(LiveRoom room) {
  for (final String candidate in <String>[
    room.normalizedUrl,
    room.sourceUrl,
    room.originalLiveRoomUrl,
  ]) {
    final uri = _parseHttpUri(candidate);
    if (uri != null) {
      return uri;
    }
  }
  return null;
}

bool hasLiveRoomWatchSource(LiveRoom room) {
  return room.normalizedUrl.trim().isNotEmpty ||
      room.sourceUrl.trim().isNotEmpty ||
      room.originalLiveRoomUrl.trim().isNotEmpty;
}

int compareMonitorRooms(LiveRoom a, LiveRoom b) {
  final liveA = a.availabilityStatus == 2 ? 1 : 0;
  final liveB = b.availabilityStatus == 2 ? 1 : 0;
  if (liveA != liveB) {
    return liveB.compareTo(liveA);
  }

  final recordingA = a.currentRecordingState == 2 ? 1 : 0;
  final recordingB = b.currentRecordingState == 2 ? 1 : 0;
  if (recordingA != recordingB) {
    return recordingB.compareTo(recordingA);
  }

  final priorityA = (a.isPinned || a.isPriority) ? 1 : 0;
  final priorityB = (b.isPinned || b.isPriority) ? 1 : 0;
  if (priorityA != priorityB) {
    return priorityB.compareTo(priorityA);
  }

  return b.updatedAt.compareTo(a.updatedAt);
}

Uri? _parseHttpUri(String? rawValue) {
  final trimmed = rawValue?.trim() ?? '';
  if (trimmed.isEmpty) {
    return null;
  }

  final uri = Uri.tryParse(trimmed);
  if (uri == null || !uri.hasScheme || uri.host.isEmpty) {
    return null;
  }

  if (uri.scheme != 'http' && uri.scheme != 'https') {
    return null;
  }

  return uri;
}
