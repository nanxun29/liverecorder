/// Terminal and non-terminal states reported by `/api/operations`.
enum OperationJobStatus {
  queued,
  running,
  succeeded,
  failed,
  cancelled,
  unknown;

  static OperationJobStatus parse(String? raw) {
    switch (raw?.trim().toLowerCase()) {
      case 'queued':
        return OperationJobStatus.queued;
      case 'running':
        return OperationJobStatus.running;
      case 'succeeded':
      case 'success':
      case 'completed':
        return OperationJobStatus.succeeded;
      case 'failed':
      case 'faulted':
        return OperationJobStatus.failed;
      case 'cancelled':
      case 'canceled':
        return OperationJobStatus.cancelled;
      default:
        return OperationJobStatus.unknown;
    }
  }

  bool get isTerminal =>
      this == OperationJobStatus.succeeded ||
      this == OperationJobStatus.failed ||
      this == OperationJobStatus.cancelled;
}

/// Mirrors the backend `OperationJob` contract returned by long running
/// endpoints (202 Accepted) and by `/api/operations`.
class OperationJob {
  const OperationJob({
    required this.id,
    required this.kind,
    required this.status,
    this.stage,
    this.message,
    this.progressCurrent = 0,
    this.progressTotal = 0,
    this.progressPercent,
    this.progressUnit,
    this.warnings = const <String>[],
    this.errorMessage,
    this.result,
    this.createdAt,
    this.startedAt,
    this.completedAt,
    this.cancelRequestedAt,
    this.canCancel = false,
  });

  factory OperationJob.fromJson(Map<String, dynamic> json) {
    return OperationJob(
      id: json['id']?.toString() ?? '',
      kind: json['kind']?.toString() ?? '',
      status: json['status']?.toString() ?? '',
      stage: _asNullableString(json['stage']),
      message: _asNullableString(json['message']),
      progressCurrent: _asNum(json['progressCurrent']),
      progressTotal: _asNum(json['progressTotal']),
      progressPercent: _asNullableNum(json['progressPercent']),
      progressUnit: _asNullableString(json['progressUnit']),
      warnings: _asStringList(json['warnings']),
      errorMessage: _asNullableString(json['errorMessage']),
      result: _asMapOrNull(json['result']),
      createdAt: _asNullableString(json['createdAt']),
      startedAt: _asNullableString(json['startedAt']),
      completedAt: _asNullableString(json['completedAt']),
      cancelRequestedAt: _asNullableString(json['cancelRequestedAt']),
      canCancel: json['canCancel'] as bool? ?? false,
    );
  }

  final String id;
  final String kind;
  final String status;
  final String? stage;
  final String? message;
  final num progressCurrent;
  final num progressTotal;
  final num? progressPercent;
  final String? progressUnit;
  final List<String> warnings;
  final String? errorMessage;
  final Map<String, dynamic>? result;
  final String? createdAt;
  final String? startedAt;
  final String? completedAt;
  final String? cancelRequestedAt;
  final bool canCancel;

  OperationJobStatus get statusKind => OperationJobStatus.parse(status);

  bool get isTerminal => statusKind.isTerminal;

  bool get isActive => !isTerminal;

  bool get isCancellationRequested =>
      cancelRequestedAt != null && cancelRequestedAt!.trim().isNotEmpty;

  bool get canRequestCancel =>
      canCancel && !isTerminal && !isCancellationRequested;

  /// `null` when the backend did not report any measurable progress yet, which
  /// the progress sheet renders as an indeterminate indicator.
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

  String get progressLabel {
    final percent = progressPercent;
    if (percent != null && percent > 0) {
      return '${_formatNumber(percent)}%';
    }
    if (progressTotal > 0) {
      final unit = (progressUnit ?? '').trim();
      return '${_formatNumber(progressCurrent)}/${_formatNumber(progressTotal)}$unit';
    }
    return '处理中';
  }

  String get statusLabel {
    switch (statusKind) {
      case OperationJobStatus.queued:
        return '排队中';
      case OperationJobStatus.running:
        return '进行中';
      case OperationJobStatus.succeeded:
        return '已完成';
      case OperationJobStatus.failed:
        return '失败';
      case OperationJobStatus.cancelled:
        return '已取消';
      case OperationJobStatus.unknown:
        return '处理中';
    }
  }

  String get kindLabel {
    switch (kind) {
      case 'media.transcodeFile':
        return '视频转码';
      case 'liveRooms.import':
        return '导入直播间';
      case 'recordTasks.delete':
        return '删除录像';
      case 'recordTasks.deleteCompleted':
        return '清理已完成录像';
      case 'recordTasks.deleteMissingFiles':
        return '清理丢失文件';
      case 'recordTasks.upload':
        return '上传录像';
      case 'recordSessions.upload':
        return '上传会话';
      case 'recovery.liveRooms.retryAll':
        return '批量重试直播间';
      case 'recovery.finalizations.resumeAll':
        return '批量补完录像';
      case 'cleanup.retention':
        return '保留清理';
      case 'reports.daily.push':
        return '推送日报';
      default:
        return kind.trim().isEmpty ? '后台任务' : kind;
    }
  }

  OperationJob copyWith({
    String? status,
    String? stage,
    String? message,
    num? progressCurrent,
    num? progressTotal,
    num? progressPercent,
    String? progressUnit,
    List<String>? warnings,
    String? errorMessage,
    Map<String, dynamic>? result,
    String? cancelRequestedAt,
    bool? canCancel,
  }) {
    return OperationJob(
      id: id,
      kind: kind,
      status: status ?? this.status,
      stage: stage ?? this.stage,
      message: message ?? this.message,
      progressCurrent: progressCurrent ?? this.progressCurrent,
      progressTotal: progressTotal ?? this.progressTotal,
      progressPercent: progressPercent ?? this.progressPercent,
      progressUnit: progressUnit ?? this.progressUnit,
      warnings: warnings ?? this.warnings,
      errorMessage: errorMessage ?? this.errorMessage,
      result: result ?? this.result,
      createdAt: createdAt,
      startedAt: startedAt,
      completedAt: completedAt,
      cancelRequestedAt: cancelRequestedAt ?? this.cancelRequestedAt,
      canCancel: canCancel ?? this.canCancel,
    );
  }

  @override
  String toString() => 'OperationJob(id: $id, kind: $kind, status: $status)';
}

String _formatNumber(num value) {
  if (value == value.roundToDouble()) {
    return value.toStringAsFixed(0);
  }
  return value.toStringAsFixed(1);
}

String? _asNullableString(dynamic value) {
  if (value == null) {
    return null;
  }
  final text = value.toString();
  return text.isEmpty ? null : text;
}

num _asNum(dynamic value) {
  if (value is num) {
    return value;
  }
  return num.tryParse(value?.toString() ?? '') ?? 0;
}

num? _asNullableNum(dynamic value) {
  if (value == null) {
    return null;
  }
  return _asNum(value);
}

List<String> _asStringList(dynamic value) {
  if (value is List) {
    return value.map((dynamic item) => item.toString()).toList(growable: false);
  }
  return const <String>[];
}

Map<String, dynamic>? _asMapOrNull(dynamic value) {
  if (value is Map<String, dynamic>) {
    return value;
  }
  if (value is Map) {
    return value.map(
      (Object? key, Object? item) => MapEntry(key.toString(), item),
    );
  }
  return null;
}
