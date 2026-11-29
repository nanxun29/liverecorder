import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/utils/formatters.dart';
import 'package:live_recorder_mobile/core/utils/status_labels.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';
import 'package:live_recorder_mobile/core/widgets/app_empty_state.dart';
import 'package:live_recorder_mobile/core/widgets/app_error_card.dart';
import 'package:live_recorder_mobile/core/widgets/app_search_bar.dart';
import 'package:live_recorder_mobile/core/widgets/skeleton_card.dart';
import 'package:live_recorder_mobile/features/live_recorder/data/models/live_recorder_models.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/detail_controllers.dart';

class LogsPage extends StatefulWidget {
  const LogsPage({super.key, required this.controller});

  final LogsController controller;

  @override
  State<LogsPage> createState() => _LogsPageState();
}

class _LogsPageState extends State<LogsPage> {
  late final TextEditingController _searchController = TextEditingController(
    text: widget.controller.query,
  );

  @override
  void initState() {
    super.initState();
    if (!widget.controller.hasData) {
      widget.controller.refresh();
    }
  }

  @override
  void dispose() {
    _searchController.dispose();
    widget.controller.dispose();
    super.dispose();
  }

  Future<void> _setLevelAndRefresh(int? level) async {
    widget.controller.setLevel(level);
    await widget.controller.refresh();
  }

  Future<void> _setQueryAndRefresh(String query) async {
    widget.controller.setQuery(query);
    await widget.controller.refresh();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('操作日志')),
      body: ListenableBuilder(
        listenable: widget.controller,
        builder: (BuildContext context, _) {
          return RefreshIndicator(
            onRefresh: () => widget.controller.refresh(),
            child: ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.fromLTRB(16, 12, 16, 24),
              children: <Widget>[
                AppSearchBar(
                  controller: _searchController,
                  hintText: '搜索日志内容 / 分类',
                  onSubmitted: (String value) => _setQueryAndRefresh(value),
                  onChanged: widget.controller.setQuery,
                ),
                const SizedBox(height: 12),
                Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: <Widget>[
                    FilterChip(
                      selected: widget.controller.level == null,
                      onSelected: (_) => _setLevelAndRefresh(null),
                      label: const Text('全部'),
                    ),
                    FilterChip(
                      selected: widget.controller.level == 1,
                      onSelected: (_) => _setLevelAndRefresh(1),
                      label: const Text('信息'),
                    ),
                    FilterChip(
                      selected: widget.controller.level == 2,
                      onSelected: (_) => _setLevelAndRefresh(2),
                      label: const Text('警告'),
                    ),
                    FilterChip(
                      selected: widget.controller.level == 3,
                      onSelected: (_) => _setLevelAndRefresh(3),
                      label: const Text('错误'),
                    ),
                  ],
                ),
                const SizedBox(height: 12),
                if (widget.controller.isLoading && !widget.controller.hasData)
                  const SkeletonCard(height: 180)
                else if (widget.controller.errorMessage != null &&
                    !widget.controller.hasData)
                  AppErrorCard(
                    message: widget.controller.errorMessage!,
                    onRetry: () {
                      widget.controller.refresh();
                    },
                  )
                else if (widget.controller.logs.isEmpty)
                  const AppEmptyState(
                    title: '暂无日志',
                    description: '当前筛选条件下没有可展示的真实日志。',
                  )
                else
                  ...widget.controller.logs.map((SystemLog log) {
                    return Padding(
                      padding: const EdgeInsets.only(bottom: 12),
                      child: AppCard(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: <Widget>[
                            Row(
                              children: <Widget>[
                                Expanded(
                                  child: Text(
                                    log.message,
                                    style: const TextStyle(
                                      color: Color(0xFF0F172A),
                                      fontWeight: FontWeight.w700,
                                    ),
                                  ),
                                ),
                                _LogLevelBadge(level: log.level),
                              ],
                            ),
                            const SizedBox(height: 8),
                            Wrap(
                              spacing: 8,
                              runSpacing: 8,
                              children: <Widget>[
                                _InfoChip(label: '分类', value: log.category),
                                _InfoChip(
                                  label: '时间',
                                  value: formatDateTime(log.createdAt),
                                ),
                                if ((log.liveRoomId ?? '').isNotEmpty)
                                  _InfoChip(
                                    label: '房间',
                                    value: log.liveRoomId!,
                                  ),
                                if ((log.recordTaskId ?? '').isNotEmpty)
                                  _InfoChip(
                                    label: '任务',
                                    value: log.recordTaskId!,
                                  ),
                              ],
                            ),
                            if ((log.detail ?? '')
                                .trim()
                                .isNotEmpty) ...<Widget>[
                              const SizedBox(height: 10),
                              Text(
                                log.detail!,
                                style: const TextStyle(
                                  color: Color(0xFF64748B),
                                  height: 1.5,
                                ),
                              ),
                            ],
                          ],
                        ),
                      ),
                    );
                  }),
              ],
            ),
          );
        },
      ),
    );
  }
}

class _LogLevelBadge extends StatelessWidget {
  const _LogLevelBadge({required this.level});

  final int level;

  @override
  Widget build(BuildContext context) {
    final color = switch (level) {
      3 => const Color(0xFFDC2626),
      2 => const Color(0xFFF59E0B),
      _ => const Color(0xFF2563EB),
    };
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.10),
        borderRadius: BorderRadius.circular(999),
      ),
      child: Text(
        logLevelLabel(level),
        style: TextStyle(
          color: color,
          fontWeight: FontWeight.w700,
          fontSize: 12,
        ),
      ),
    );
  }
}

class _InfoChip extends StatelessWidget {
  const _InfoChip({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: const Color(0xFFF8FAFC),
        borderRadius: BorderRadius.circular(12),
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
