enum StatusTone { gray, green, blue, yellow, red, orange, indigo }

const Map<int, String> availabilityLabelMap = <int, String>{
  0: '未知',
  1: '已下播',
  2: '直播中',
};

const Map<int, String> recordingStateLabelMap = <int, String>{
  0: '已下播',
  1: '直播中',
  2: '录制中',
};

const Map<int, String> taskStatusLabelMap = <int, String>{
  0: '待处理',
  1: '启动中',
  2: '录制中',
  3: '停止中',
  4: '已完成',
  5: '失败',
  6: '已停止',
  7: '处理中',
};

const Map<int, String> logLevelLabelMap = <int, String>{
  0: '跟踪',
  1: '信息',
  2: '警告',
  3: '错误',
};

const Map<int, String> outputFormatLabelMap = <int, String>{0: 'MP4', 1: 'TS'};

const Map<int, String> saveModeLabelMap = <int, String>{0: '单文件', 1: '分段'};

const Map<int, String> recordingTemplateLabelMap = <int, String>{
  0: '直接封装',
  1: '均衡 MP4',
  2: '归档 TS',
};

const Map<String, String> qualityLabelMap = <String, String>{
  'origin': '原画',
  'FULL_HD': '超清',
  'HD': '高清',
  'SD': '标清',
};

const Map<int, String> platformLabelMap = <int, String>{
  0: '未知',
  1: 'Douyin',
  2: 'Bilibili',
  3: 'Huya',
  4: 'Douyu',
  5: 'Kuaishou',
  6: 'TikTok',
  7: 'Xiaohongshu',
  8: 'YouTube',
  9: 'Twitch',
  10: 'PandaTV',
  11: 'Migu',
};

const Map<int, String> uploadStatusLabelMap = <int, String>{
  0: '未上传',
  1: '已上传',
  2: '上传失败',
};

const Map<String, String> autoStartDecisionLabelMap = <String, String>{
  'started': '已启动',
  'skipped_disabled': '已禁用',
  'skipped_storage': '存储不足',
  'skipped_active_session': '已有活动会话',
  'skipped_offline': '房间未开播',
  'skipped_debounce': '触发防抖中',
  'failed_startup': '启动失败',
  'poll_failed_transient': '轮询临时失败',
  'poll_failed': '轮询失败',
};

String availabilityLabel(int? value) => availabilityLabelMap[value] ?? '未知';

String recordingStateLabel(int? value) => recordingStateLabelMap[value] ?? '未知';

String taskStatusLabel(int? value) => taskStatusLabelMap[value] ?? '未知';

String logLevelLabel(int? value) => logLevelLabelMap[value] ?? '未知';

String outputFormatLabel(int? value) => outputFormatLabelMap[value] ?? '--';

String saveModeLabel(int? value) => saveModeLabelMap[value] ?? '--';

String recordingTemplateLabel(int? value) =>
    recordingTemplateLabelMap[value] ?? '--';

String qualityLabel(String? value) =>
    qualityLabelMap[value] ?? (value == null || value.isEmpty ? '--' : value);

String platformLabel(int? value) => platformLabelMap[value] ?? '未知';

String uploadStatusLabel(int? value) => uploadStatusLabelMap[value] ?? '未知';

String autoStartDecisionLabel(String? value) =>
    autoStartDecisionLabelMap[value] ??
    (value == null || value.isEmpty ? '暂无事件' : value);

bool isTaskActive(int? value) =>
    value == 1 || value == 2 || value == 3 || value == 7;

bool isTaskFailed(int? value) => value == 5;

StatusTone toneForStatus({String? keyword, int? value, String? context}) {
  if (context == 'availability') {
    return value == 2 ? StatusTone.green : StatusTone.gray;
  }

  if (context == 'recording') {
    if (value == 2) {
      return StatusTone.blue;
    }
    if (value == 1) {
      return StatusTone.green;
    }
    return StatusTone.gray;
  }

  if (context == 'task' || context == 'session') {
    switch (value) {
      case 0:
        return StatusTone.yellow;
      case 1:
      case 7:
        return StatusTone.indigo;
      case 2:
        return StatusTone.blue;
      case 3:
        return StatusTone.orange;
      case 4:
        return StatusTone.green;
      case 5:
        return StatusTone.red;
      default:
        return StatusTone.gray;
    }
  }

  if (context == 'upload') {
    if (value == 1) {
      return StatusTone.green;
    }
    if (value == 2) {
      return StatusTone.red;
    }
  }

  final normalized = keyword?.toLowerCase() ?? '';
  if (<String>[
    'live',
    'online',
    'living',
    '直播中',
    'completed',
    'archived',
  ].any(normalized.contains)) {
    return StatusTone.green;
  }
  if (<String>['recording', '录制中'].any(normalized.contains)) {
    return StatusTone.blue;
  }
  if (<String>['pending', 'queued', '待'].any(normalized.contains)) {
    return StatusTone.yellow;
  }
  if (<String>['retry', 'stopping', '停止中'].any(normalized.contains)) {
    return StatusTone.orange;
  }
  if (<String>['process', 'transcod'].any(normalized.contains)) {
    return StatusTone.indigo;
  }
  if (<String>['error', 'fail', '异常', '错误'].any(normalized.contains)) {
    return StatusTone.red;
  }
  return StatusTone.gray;
}
