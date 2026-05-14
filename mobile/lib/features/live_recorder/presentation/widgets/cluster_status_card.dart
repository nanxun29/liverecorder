import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';

class ClusterStatusCard extends StatelessWidget {
  const ClusterStatusCard({
    super.key,
    required this.healthLabel,
    required this.nodeCountLabel,
    required this.concurrentRecordingLabel,
    required this.storageLabel,
  });

  final String healthLabel;
  final String nodeCountLabel;
  final String concurrentRecordingLabel;
  final String storageLabel;

  @override
  Widget build(BuildContext context) {
    final items = <({String label, String value})>[
      (label: '健康状态', value: healthLabel),
      (label: '节点数量', value: nodeCountLabel),
      (label: '并发录制', value: concurrentRecordingLabel),
      (label: '存储状态', value: storageLabel),
    ];

    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          const Text(
            '集群概览',
            style: TextStyle(
              color: Color(0xFF64748B),
              fontSize: 12,
              fontWeight: FontWeight.w700,
            ),
          ),
          const SizedBox(height: 16),
          LayoutBuilder(
            builder: (BuildContext context, BoxConstraints constraints) {
              final isTwoColumn = constraints.maxWidth >= 320;
              final itemWidth =
                  isTwoColumn ? (constraints.maxWidth - 12) / 2 : constraints.maxWidth;

              return Wrap(
                spacing: 12,
                runSpacing: 12,
                children: items.map((({String label, String value}) item) {
                  return SizedBox(
                    width: itemWidth,
                    child: _FactCard(
                      label: item.label,
                      value: item.value,
                    ),
                  );
                }).toList(growable: false),
              );
            },
          ),
        ],
      ),
    );
  }
}

class _FactCard extends StatelessWidget {
  const _FactCard({
    required this.label,
    required this.value,
  });

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: const Color(0xFFF8FAFC),
        borderRadius: BorderRadius.circular(16),
        border: Border.all(color: const Color(0xFFE2E8F0)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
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
            value,
            maxLines: 2,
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
