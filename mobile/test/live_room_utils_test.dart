import 'package:flutter_test/flutter_test.dart';
import 'package:live_recorder_mobile/core/utils/live_room_utils.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

void main() {
  group('resolveLiveRoomWatchUri', () {
    test('uses normalized url first', () {
      final room = _buildRoom(
        normalizedUrl: 'https://www.douyin.com/live/normalized',
        sourceUrl: 'https://www.douyin.com/live/source',
        originalLiveRoomUrl: 'https://www.douyin.com/live/original',
      );

      final uri = resolveLiveRoomWatchUri(room);

      expect(uri?.toString(), 'https://www.douyin.com/live/normalized');
    });

    test('falls back to source and original room url', () {
      final room = _buildRoom(
        normalizedUrl: 'javascript:void(0)',
        sourceUrl: 'https://www.douyin.com/live/source',
        originalLiveRoomUrl: 'https://www.douyin.com/live/original',
      );

      final uri = resolveLiveRoomWatchUri(room);

      expect(uri?.toString(), 'https://www.douyin.com/live/source');
    });

    test('returns null when no valid http url exists', () {
      final room = _buildRoom(
        normalizedUrl: 'file:///tmp/demo',
        sourceUrl: '',
        originalLiveRoomUrl: 'javascript:void(0)',
      );

      expect(resolveLiveRoomWatchUri(room), isNull);
      expect(hasLiveRoomWatchSource(room), isTrue);
    });
  });

  group('compareMonitorRooms', () {
    test('sorts live rooms before offline rooms', () {
      final liveRoom = _buildRoom(
        id: 'live',
        availabilityStatus: 2,
        currentRecordingState: 0,
      );
      final offlineRoom = _buildRoom(
        id: 'offline',
        availabilityStatus: 1,
        currentRecordingState: 2,
      );

      final rooms = <LiveRoom>[offlineRoom, liveRoom]
        ..sort(compareMonitorRooms);

      expect(rooms.first.id, 'live');
    });

    test(
      'sorts recording rooms before non-recording rooms inside same live group',
      () {
        final recordingRoom = _buildRoom(
          id: 'recording',
          availabilityStatus: 2,
          currentRecordingState: 2,
        );
        final idleRoom = _buildRoom(
          id: 'idle',
          availabilityStatus: 2,
          currentRecordingState: 1,
        );

        final rooms = <LiveRoom>[idleRoom, recordingRoom]
          ..sort(compareMonitorRooms);

        expect(rooms.first.id, 'recording');
      },
    );
  });
}

LiveRoom _buildRoom({
  String id = 'room-1',
  int availabilityStatus = 1,
  int currentRecordingState = 0,
  bool isPinned = false,
  bool isPriority = false,
  String normalizedUrl = '',
  String sourceUrl = '',
  String originalLiveRoomUrl = '',
  String updatedAt = '2026-05-14T10:00:00Z',
}) {
  return LiveRoom(
    id: id,
    platform: 1,
    platformName: 'Douyin',
    sourceUrl: sourceUrl,
    roomId: '123456',
    normalizedUrl: normalizedUrl,
    title: 'Demo room',
    anchorName: 'Anchor',
    anchorId: 'anchor-1',
    avatarUrl: null,
    coverUrl: null,
    remark: null,
    isPinned: isPinned,
    alias: null,
    isPriority: isPriority,
    pollingIntervalSecondsOverride: null,
    originalLiveRoomUrl: originalLiveRoomUrl,
    overrides: LiveRoomSettingsOverrides.fromJson(const <String, dynamic>{}),
    effectiveSettings: LiveRoomEffectiveSettings.fromJson(
      const <String, dynamic>{},
    ),
    isEnabled: true,
    availabilityStatus: availabilityStatus,
    currentRecordingState: currentRecordingState,
    lastAutoStartDecisionCode: null,
    lastAutoStartDecisionSummary: null,
    lastAutoStartDecisionDetail: null,
    lastAutoStartDecisionAt: null,
    lastCheckedAt: null,
    createdAt: '2026-05-14T08:00:00Z',
    updatedAt: updatedAt,
  );
}
