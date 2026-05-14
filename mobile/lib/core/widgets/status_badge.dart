import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/utils/status_labels.dart';

class StatusBadge extends StatelessWidget {
  const StatusBadge({
    super.key,
    required this.status,
    this.label,
    this.context,
  });

  final Object? status;
  final String? label;
  final String? context;

  @override
  Widget build(BuildContext context) {
    final tone = toneForStatus(
      value: status is int ? status as int : null,
      keyword: status?.toString(),
      context: this.context,
    );
    final style = _styleFor(tone);

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
      decoration: BoxDecoration(
        color: style.background,
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: style.border),
      ),
      child: Text(
        label ?? status?.toString() ?? '--',
        style: TextStyle(
          color: style.foreground,
          fontSize: 11,
          fontWeight: FontWeight.w700,
        ),
      ),
    );
  }

  _BadgeStyle _styleFor(StatusTone tone) {
    switch (tone) {
      case StatusTone.green:
        return const _BadgeStyle(
          background: Color(0xFFECFDF5),
          foreground: Color(0xFF047857),
          border: Color(0xFFA7F3D0),
        );
      case StatusTone.blue:
        return const _BadgeStyle(
          background: Color(0xFFEFF6FF),
          foreground: Color(0xFF1D4ED8),
          border: Color(0xFFBFDBFE),
        );
      case StatusTone.yellow:
        return const _BadgeStyle(
          background: Color(0xFFFFFBEB),
          foreground: Color(0xFFB45309),
          border: Color(0xFFFDE68A),
        );
      case StatusTone.red:
        return const _BadgeStyle(
          background: Color(0xFFFEF2F2),
          foreground: Color(0xFFB91C1C),
          border: Color(0xFFFECACA),
        );
      case StatusTone.orange:
        return const _BadgeStyle(
          background: Color(0xFFFFF7ED),
          foreground: Color(0xFFC2410C),
          border: Color(0xFFFED7AA),
        );
      case StatusTone.indigo:
        return const _BadgeStyle(
          background: Color(0xFFEEF2FF),
          foreground: Color(0xFF4338CA),
          border: Color(0xFFC7D2FE),
        );
      case StatusTone.gray:
        return const _BadgeStyle(
          background: Color(0xFFF1F5F9),
          foreground: Color(0xFF475569),
          border: Color(0xFFE2E8F0),
        );
    }
  }
}

class _BadgeStyle {
  const _BadgeStyle({
    required this.background,
    required this.foreground,
    required this.border,
  });

  final Color background;
  final Color foreground;
  final Color border;
}

