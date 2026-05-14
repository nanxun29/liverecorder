import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/utils/formatters.dart';
import 'package:live_recorder_mobile/core/utils/live_room_utils.dart';
import 'package:live_recorder_mobile/core/utils/status_labels.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';
import 'package:live_recorder_mobile/core/widgets/status_badge.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class RoomPreviewCard extends StatelessWidget {
  const RoomPreviewCard({
    super.key,
    required this.room,
    required this.session,
    required this.recentEvent,
    required this.onTap,
    this.onWatchLive,
  });

  final LiveRoom room;
  final RecordSession? session;
  final String recentEvent;
  final VoidCallback onTap;
  final VoidCallback? onWatchLive;

  @override
  Widget build(BuildContext context) {
    final preview = room.coverUrl;
    final canWatchLive = hasLiveRoomWatchSource(room);

    return AppCard(
      onTap: onTap,
      padding: EdgeInsets.zero,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          AspectRatio(
            aspectRatio: 16 / 9,
            child: ClipRRect(
              borderRadius: const BorderRadius.vertical(top: Radius.circular(24)),
              child: Stack(
                fit: StackFit.expand,
                children: <Widget>[
                  if (preview != null && preview.isNotEmpty)
                    Image.network(
                      preview,
                      fit: BoxFit.cover,
                      errorBuilder: (
                        BuildContext context,
                        Object error,
                        StackTrace? stackTrace,
                      ) =>
                          _FallbackPreview(room: room),
                    )
                  else
                    _FallbackPreview(room: room),
                  Container(
                    decoration: BoxDecoration(
                      gradient: LinearGradient(
                        begin: Alignment.topCenter,
                        end: Alignment.bottomCenter,
                        colors: <Color>[
                          Colors.black.withValues(alpha: 0.08),
                          Colors.black.withValues(alpha: 0.42),
                        ],
                      ),
                    ),
                  ),
                  Positioned(
                    left: 12,
                    top: 12,
                    child: StatusBadge(
                      status: room.availabilityStatus,
                      context: 'availability',
                      label: availabilityLabel(room.availabilityStatus),
                    ),
                  ),
                  if (canWatchLive && onWatchLive != null)
                    Positioned(
                      right: 12,
                      bottom: 12,
                      child: IconButton.filledTonal(
                        onPressed: onWatchLive,
                        tooltip: '观看直播',
                        icon: const Icon(Icons.play_circle_fill_rounded),
                      ),
                    ),
                ],
              ),
            ),
          ),
          Padding(
            padding: const EdgeInsets.all(18),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: <Widget>[
                Text(
                  room.title ?? room.anchorName ?? room.roomId,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(
                    color: Color(0xFF0F172A),
                    fontWeight: FontWeight.w700,
                    fontSize: 16,
                  ),
                ),
                const SizedBox(height: 6),
                Text(
                  '${room.platformName.isEmpty ? '--' : room.platformName} · Room ${room.roomId.isEmpty ? '--' : room.roomId}',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(
                    color: Color(0xFF64748B),
                  ),
                ),
                const SizedBox(height: 12),
                StatusBadge(
                  status: room.currentRecordingState,
                  context: 'recording',
                  label: recordingStateLabel(room.currentRecordingState),
                ),
                const SizedBox(height: 12),
                const Row(
                  children: <Widget>[
                    Expanded(
                      child: _PreviewFact(
                        label: '在线人数',
                        value: '--',
                      ),
                    ),
                    SizedBox(width: 10),
                    Expanded(
                      child: _PreviewFact(
                        label: '码率',
                        value: '--',
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 10),
                Row(
                  children: <Widget>[
                    Expanded(
                      child: _PreviewFact(
                        label: '录制时长',
                        value: formatDurationSeconds(_duration),
                      ),
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: _PreviewFact(
                        label: '最近事件',
                        value: recentEvent,
                        maxLines: 2,
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }

  num? get _duration {
    final startedAt = DateTime.tryParse(session?.startedAt ?? '');
    if (startedAt == null) {
      return session?.tasks.isNotEmpty == true
          ? session?.tasks.last.durationSeconds
          : null;
    }
    return DateTime.now().difference(startedAt.toLocal()).inSeconds;
  }
}

class _PreviewFact extends StatelessWidget {
  const _PreviewFact({
    required this.label,
    required this.value,
    this.maxLines = 1,
  });

  final String label;
  final String value;
  final int maxLines;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
      decoration: BoxDecoration(
        color: const Color(0xFFF8FAFC),
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: const Color(0xFFE2E8F0)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          Text(
            label,
            style: const TextStyle(
              color: Color(0xFF64748B),
              fontSize: 12,
              fontWeight: FontWeight.w600,
            ),
          ),
          const SizedBox(height: 6),
          Text(
            value.isEmpty ? '--' : value,
            maxLines: maxLines,
            overflow: TextOverflow.ellipsis,
            style: const TextStyle(
              color: Color(0xFF0F172A),
              fontWeight: FontWeight.w700,
              height: 1.35,
            ),
          ),
        ],
      ),
    );
  }
}

class _FallbackPreview extends StatelessWidget {
  const _FallbackPreview({
    this.room,
  });

  final LiveRoom? room;

  @override
  Widget build(BuildContext context) {
    return DecoratedBox(
      decoration: const BoxDecoration(
        gradient: LinearGradient(
          colors: <Color>[Color(0xFF0F172A), Color(0xFF1E293B)],
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
        ),
      ),
      child: Center(
        child: Text(
          room?.platformName ?? 'LiveRecorder',
          style: const TextStyle(
            color: Colors.white70,
            fontWeight: FontWeight.w700,
            letterSpacing: 1.2,
          ),
        ),
      ),
    );
  }
}
