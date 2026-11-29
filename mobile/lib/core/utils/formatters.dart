import 'package:intl/intl.dart';

final DateFormat _dateTimeFormat = DateFormat('yyyy-MM-dd HH:mm');
final DateFormat _timeFormat = DateFormat('HH:mm');
final DateFormat _dateFormat = DateFormat('yyyy-MM-dd');

String formatDateTime(String? value) {
  if (value == null || value.trim().isEmpty) {
    return '--';
  }

  final dateTime = DateTime.tryParse(value)?.toLocal();
  if (dateTime == null) {
    return '--';
  }

  return _dateTimeFormat.format(dateTime);
}

String formatTime(String? value) {
  if (value == null || value.trim().isEmpty) {
    return '--';
  }

  final dateTime = DateTime.tryParse(value)?.toLocal();
  if (dateTime == null) {
    return '--';
  }

  return _timeFormat.format(dateTime);
}

String formatDateOnly(String? value) {
  if (value == null || value.trim().isEmpty) {
    return '--';
  }

  final dateTime = DateTime.tryParse(value)?.toLocal();
  if (dateTime == null) {
    return '--';
  }

  return _dateFormat.format(dateTime);
}

String formatDurationSeconds(num? seconds) {
  if (seconds == null) {
    return '--';
  }

  final totalSeconds = seconds.round();
  final hours = totalSeconds ~/ 3600;
  final minutes = (totalSeconds % 3600) ~/ 60;
  final remainingSeconds = totalSeconds % 60;

  if (hours > 0) {
    return '${hours}h ${minutes}m';
  }
  if (minutes > 0) {
    return '${minutes}m ${remainingSeconds}s';
  }
  return '${remainingSeconds}s';
}

String formatBytes(num? bytes) {
  if (bytes == null) {
    return '--';
  }

  const units = <String>['B', 'KB', 'MB', 'GB', 'TB'];
  var value = bytes.toDouble();
  var index = 0;
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024;
    index += 1;
  }

  final fractionDigits = index == 0
      ? 0
      : index == 1
      ? 1
      : 2;
  return '${value.toStringAsFixed(fractionDigits)} ${units[index]}';
}

String valueOrDash(Object? value) {
  if (value == null) {
    return '--';
  }
  final text = value.toString().trim();
  return text.isEmpty ? '--' : text;
}
