import 'dart:async';

import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/utils/formatters.dart';
import 'package:live_recorder_mobile/core/utils/status_labels.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';
import 'package:live_recorder_mobile/core/widgets/status_badge.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

class RecordingFileCard extends StatefulWidget {
  const RecordingFileCard({
    super.key,
    required this.task,
    required this.detail,
    required this.onTap,
    required this.onDownload,
    required this.onVisible,
  });

  final RecordTask task;
  final RecordTaskDetail? detail;
  final VoidCallback onTap;
  final VoidCallback? onDownload;
  final VoidCallback onVisible;

  @override
  State<RecordingFileCard> createState() => _RecordingFileCardState();
}

class _RecordingFileCardState extends State<RecordingFileCard> {
  @override
  void initState() {
    super.initState();
    unawaited(Future<void>.microtask(widget.onVisible));
  }

  @override
  Widget build(BuildContext context) {
    final fileName = (widget.task.outputFilePath ?? '')
        .split(RegExp(r'[\\/]'))
        .last;
    return AppCard(
      onTap: widget.onTap,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          Row(
            children: <Widget>[
              Expanded(
                child: Text(
                  fileName.isEmpty ? '--' : fileName,
                  style: const TextStyle(
                    color: Color(0xFF0F172A),
                    fontWeight: FontWeight.w700,
                    fontSize: 16,
                  ),
                ),
              ),
              StatusBadge(
                status: widget.task.status,
                context: 'task',
                label: taskStatusLabel(widget.task.status),
              ),
            ],
          ),
          const SizedBox(height: 8),
          Text(
            widget.task.liveRoomTitle.isEmpty
                ? '--'
                : widget.task.liveRoomTitle,
            style: const TextStyle(color: Color(0xFF64748B)),
          ),
          const SizedBox(height: 12),
          Wrap(
            spacing: 10,
            runSpacing: 10,
            children: <Widget>[
              _InfoPill(
                label: '大小',
                value: formatBytes(widget.detail?.result?.fileSizeBytes),
              ),
              _InfoPill(
                label: '时长',
                value: formatDurationSeconds(
                  widget.detail?.result?.durationSeconds ??
                      widget.task.durationSeconds,
                ),
              ),
              _InfoPill(
                label: '创建时间',
                value: formatDateTime(widget.task.createdAt),
              ),
              _InfoPill(
                label: '所属房间',
                value: widget.task.roomId.isEmpty ? '--' : widget.task.roomId,
              ),
            ],
          ),
          const SizedBox(height: 12),
          Row(
            children: <Widget>[
              FilledButton.tonal(
                onPressed: widget.onTap,
                child: const Text('详情'),
              ),
              const SizedBox(width: 12),
              FilledButton(
                onPressed: widget.onDownload,
                child: const Text('下载'),
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _InfoPill extends StatelessWidget {
  const _InfoPill({required this.label, required this.value});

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
