import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/utils/formatters.dart';
import 'package:live_recorder_mobile/core/utils/status_labels.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';
import 'package:live_recorder_mobile/core/widgets/status_badge.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class RoomCard extends StatelessWidget {
  const RoomCard({
    super.key,
    required this.room,
    required this.session,
    required this.recentEvent,
    required this.onTap,
    this.trailing,
  });

  final LiveRoom room;
  final RecordSession? session;
  final String recentEvent;
  final VoidCallback onTap;
  final Widget? trailing;

  @override
  Widget build(BuildContext context) {
    return AppCard(
      onTap: onTap,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: <Widget>[
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: <Widget>[
                    Text(
                      room.title ?? room.anchorName ?? room.roomId,
                      style: const TextStyle(
                        color: Color(0xFF0F172A),
                        fontSize: 16,
                        fontWeight: FontWeight.w700,
                      ),
                    ),
                    const SizedBox(height: 6),
                    Text(
                      '${room.platformName.isEmpty ? '--' : room.platformName} · ${room.roomId.isEmpty ? '--' : room.roomId}',
                      style: const TextStyle(color: Color(0xFF64748B)),
                    ),
                  ],
                ),
              ),
              ?trailing,
            ],
          ),
          const SizedBox(height: 12),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: <Widget>[
              StatusBadge(
                status: room.availabilityStatus,
                context: 'availability',
                label: availabilityLabel(room.availabilityStatus),
              ),
              StatusBadge(
                status: room.currentRecordingState,
                context: 'recording',
                label: recordingStateLabel(room.currentRecordingState),
              ),
              if (room.isPinned) ...const <Widget>[
                StatusBadge(status: 'completed', label: '置顶'),
              ],
              if (room.isPriority) ...const <Widget>[
                StatusBadge(status: 'retrying', label: '重点'),
              ],
            ],
          ),
          const SizedBox(height: 14),
          Wrap(
            spacing: 10,
            runSpacing: 10,
            children: <Widget>[
              _Fact(label: '在线人数', value: '--'),
              _Fact(label: '码率', value: '--'),
              _Fact(
                label: '录制时长',
                value: formatDurationSeconds(_recordingDurationSeconds),
              ),
              _Fact(label: '采集账号', value: '--'),
            ],
          ),
          const SizedBox(height: 14),
          Text(
            '最近事件 · $recentEvent',
            style: const TextStyle(color: Color(0xFF64748B), height: 1.45),
          ),
        ],
      ),
    );
  }

  num? get _recordingDurationSeconds {
    final startedAt = DateTime.tryParse(session?.startedAt ?? '');
    if (startedAt == null) {
      return session?.tasks.isNotEmpty == true
          ? session?.tasks.last.durationSeconds
          : null;
    }
    return DateTime.now().difference(startedAt.toLocal()).inSeconds;
  }
}

class _Fact extends StatelessWidget {
  const _Fact({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
      decoration: BoxDecoration(
        color: const Color(0xFFF8FAFC),
        borderRadius: BorderRadius.circular(14),
      ),
      child: Text(
        '$label · $value',
        style: const TextStyle(
          color: Color(0xFF475569),
          fontSize: 12,
          fontWeight: FontWeight.w600,
        ),
      ),
    );
  }
}
