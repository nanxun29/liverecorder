import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';

/// Immutable snapshot rendered by [OperationProgressSheet].
///
/// It accepts both the `OperationJob` shape and the legacy `CleanupOperation`
/// shape so every background action can share one progress UI.
class OperationProgressData {
  const OperationProgressData({
    required this.title,
    this.status,
    this.stage,
    this.message,
    this.progressCurrent = 0,
    this.progressTotal = 0,
    this.progressPercent,
    this.progressUnit,
    this.statusLabel,
    this.errorMessage,
    this.cancelRequested = false,
    this.canCancel = false,
  });

  factory OperationProgressData.fromJob(OperationJob job, {String? title}) {
    return OperationProgressData(
      title: title ?? job.kindLabel,
      status: job.status,
      stage: job.stage,
      message: job.message,
      progressCurrent: job.progressCurrent,
      progressTotal: job.progressTotal,
      progressPercent: job.progressPercent,
      progressUnit: job.progressUnit,
      statusLabel: job.statusLabel,
      errorMessage: job.errorMessage,
      cancelRequested: job.isCancellationRequested,
      canCancel: job.canRequestCancel,
    );
  }

  factory OperationProgressData.fromCleanup(
    CleanupOperation operation, {
    String? title,
  }) {
    return OperationProgressData.fromJob(
      operation.toOperationJob(),
      title: title,
    );
  }

  final String title;
  final String? status;
  final String? stage;
  final String? message;
  final num progressCurrent;
  final num progressTotal;
  final num? progressPercent;
  final String? progressUnit;
  final String? statusLabel;
  final String? errorMessage;
  final bool cancelRequested;
  final bool canCancel;

  bool get isTerminal =>
      status != null && OperationJobStatus.parse(status).isTerminal;

  bool get hasError => (errorMessage ?? '').trim().isNotEmpty;

  double? get progressFraction {
    final percent = progressPercent;
    if (percent != null && percent > 0) {
      return (percent / 100).clamp(0.0, 1.0).toDouble();
    }
    if (progressTotal > 0) {
      return (progressCurrent / progressTotal).clamp(0.0, 1.0).toDouble();
    }
    return null;
  }

  bool get isIndeterminate => progressFraction == null;

  String get progressText {
    final label = (statusLabel ?? '').trim();
    final percent = progressPercent;
    if (percent != null && percent > 0) {
      final value = '${_formatNumber(percent)}%';
      return label.isEmpty ? value : '$label · $value';
    }
    if (progressTotal > 0) {
      final unit = (progressUnit ?? '').trim();
      final value =
          '${_formatNumber(progressCurrent)}/${_formatNumber(progressTotal)}$unit';
      return label.isEmpty ? value : '$label · $value';
    }
    return label;
  }

  OperationProgressData copyWith({
    String? status,
    String? stage,
    String? message,
    num? progressCurrent,
    num? progressTotal,
    num? progressPercent,
    String? progressUnit,
    String? statusLabel,
    String? errorMessage,
    bool? cancelRequested,
    bool? canCancel,
  }) {
    return OperationProgressData(
      title: title,
      status: status ?? this.status,
      stage: stage ?? this.stage,
      message: message ?? this.message,
      progressCurrent: progressCurrent ?? this.progressCurrent,
      progressTotal: progressTotal ?? this.progressTotal,
      progressPercent: progressPercent ?? this.progressPercent,
      progressUnit: progressUnit ?? this.progressUnit,
      statusLabel: statusLabel ?? this.statusLabel,
      errorMessage: errorMessage ?? this.errorMessage,
      cancelRequested: cancelRequested ?? this.cancelRequested,
      canCancel: canCancel ?? this.canCancel,
    );
  }

  OperationProgressData asCancelled() {
    return copyWith(
      status: 'cancelled',
      statusLabel: '已取消',
      cancelRequested: true,
      canCancel: false,
    );
  }

  /// Marks a *submission* failure. The terminal flag is deliberately left unset
  /// so the sheet stays open until the user acknowledges the message.
  OperationProgressData asSubmitFailed(String detail) {
    return copyWith(
      statusLabel: '提交失败',
      errorMessage: detail,
      canCancel: false,
    );
  }
}

/// Modal sheet that renders background operation progress with a 取消 action.
class OperationProgressSheet extends StatefulWidget {
  const OperationProgressSheet({
    super.key,
    required this.data,
    this.onCancel,
    this.autoCloseOnComplete = true,
  });

  final OperationProgressData data;

  /// Invoked when the user taps 取消. The callback talks to the cancel endpoint
  /// and the sheet keeps following [data] until the job settles.
  final Future<void> Function()? onCancel;

  final bool autoCloseOnComplete;

  @override
  State<OperationProgressSheet> createState() => _OperationProgressSheetState();
}

class _OperationProgressSheetState extends State<OperationProgressSheet> {
  bool _cancelling = false;

  @override
  void didUpdateWidget(covariant OperationProgressSheet oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.autoCloseOnComplete &&
        widget.data.isTerminal &&
        !oldWidget.data.isTerminal) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted) {
          return;
        }
        Navigator.of(context).maybePop();
      });
    }
  }

  Future<void> _handleCancel() async {
    final Future<void> Function()? callback = widget.onCancel;
    if (callback == null || _cancelling) {
      return;
    }

    setState(() {
      _cancelling = true;
    });

    try {
      await callback();
    } catch (_) {
      // Cancellation failures surface through `data.errorMessage`.
    } finally {
      if (mounted) {
        setState(() {
          _cancelling = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final OperationProgressData data = widget.data;
    final bool canCancel =
        data.canCancel && widget.onCancel != null && !_cancelling;

    return SafeArea(
      top: false,
      child: Padding(
        padding: const EdgeInsets.fromLTRB(20, 4, 20, 20),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: <Widget>[
            Text(
              data.title,
              style: const TextStyle(
                color: Color(0xFF0F172A),
                fontSize: 18,
                fontWeight: FontWeight.w800,
              ),
            ),
            const SizedBox(height: 16),
            ClipRRect(
              borderRadius: BorderRadius.circular(999),
              child: LinearProgressIndicator(
                minHeight: 8,
                value: data.progressFraction,
                backgroundColor: const Color(0xFFEFF6FF),
              ),
            ),
            const SizedBox(height: 12),
            if ((data.stage ?? '').trim().isNotEmpty)
              _ProgressLine(label: '阶段', value: data.stage!.trim()),
            if (data.progressText.trim().isNotEmpty)
              _ProgressLine(label: '进度', value: data.progressText.trim()),
            if ((data.message ?? '').trim().isNotEmpty)
              _ProgressLine(label: '说明', value: data.message!.trim()),
            if (data.cancelRequested)
              const _ProgressLine(label: '取消', value: '已请求取消，等待后端确认…'),
            if (data.hasError)
              Padding(
                padding: const EdgeInsets.only(top: 8),
                child: Text(
                  data.errorMessage!,
                  style: const TextStyle(color: Color(0xFFDC2626), height: 1.5),
                ),
              ),
            const SizedBox(height: 16),
            Row(
              mainAxisAlignment: MainAxisAlignment.end,
              children: <Widget>[
                if (data.isTerminal || !data.canCancel)
                  TextButton(
                    onPressed: () => Navigator.of(context).maybePop(),
                    child: Text(data.isTerminal ? '关闭' : '后台运行'),
                  ),
                if (!data.isTerminal)
                  TextButton.icon(
                    onPressed: canCancel ? _handleCancel : null,
                    icon: _cancelling
                        ? const SizedBox(
                            width: 14,
                            height: 14,
                            child: CircularProgressIndicator(strokeWidth: 2),
                          )
                        : const Icon(Icons.close_rounded, size: 16),
                    label: Text(_cancelling ? '取消中…' : '取消'),
                  ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}

/// Shows [OperationProgressSheet] bound to a live [progress] notifier.
Future<void> showOperationProgressSheet(
  BuildContext context, {
  required ValueListenable<OperationProgressData> progress,
  Future<void> Function()? onCancel,
  bool autoCloseOnComplete = true,
}) {
  return showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    showDragHandle: true,
    builder: (BuildContext context) {
      return ValueListenableBuilder<OperationProgressData>(
        valueListenable: progress,
        builder: (BuildContext context, OperationProgressData data, _) {
          return OperationProgressSheet(
            data: data,
            onCancel: onCancel,
            autoCloseOnComplete: autoCloseOnComplete,
          );
        },
      );
    },
  );
}

class _ProgressLine extends StatelessWidget {
  const _ProgressLine({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.only(bottom: 6),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          SizedBox(
            width: 44,
            child: Text(
              label,
              style: const TextStyle(
                color: Color(0xFF94A3B8),
                fontWeight: FontWeight.w600,
                fontSize: 12,
              ),
            ),
          ),
          Expanded(
            child: Text(
              value,
              style: const TextStyle(
                color: Color(0xFF475569),
                fontWeight: FontWeight.w600,
                height: 1.4,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

String _formatNumber(num value) {
  if (value == value.roundToDouble()) {
    return value.toStringAsFixed(0);
  }
  return value.toStringAsFixed(1);
}
