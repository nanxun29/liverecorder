import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/app/app_dependencies.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/detail_controllers.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/controllers/main_controllers.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/dashboard_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/logs_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/monitor_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/profile_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/recordings_page.dart';
import 'package:live_recorder_mobile/features/live_recorder/presentation/pages/rooms_page.dart';

class MobileShellPage extends StatefulWidget {
  const MobileShellPage({super.key, required this.dependencies});

  final AppDependencies dependencies;

  @override
  State<MobileShellPage> createState() => _MobileShellPageState();
}

class _MobileShellPageState extends State<MobileShellPage>
    with WidgetsBindingObserver {
  late final DashboardController _dashboardController = DashboardController(
    liveRoomsRepository: widget.dependencies.liveRoomsRepository,
    recordingsRepository: widget.dependencies.recordingsRepository,
    recoveryRepository: widget.dependencies.recoveryRepository,
  );
  late final MonitorController _monitorController = MonitorController(
    liveRoomsRepository: widget.dependencies.liveRoomsRepository,
    recordingsRepository: widget.dependencies.recordingsRepository,
    recoveryRepository: widget.dependencies.recoveryRepository,
  );
  late final RoomsController _roomsController = RoomsController(
    liveRoomsRepository: widget.dependencies.liveRoomsRepository,
    recordingsRepository: widget.dependencies.recordingsRepository,
    recoveryRepository: widget.dependencies.recoveryRepository,
  );
  late final RecordingsController _recordingsController = RecordingsController(
    recordingsRepository: widget.dependencies.recordingsRepository,
    settingsRepository: widget.dependencies.settingsRepository,
    mediaRepository: widget.dependencies.mediaRepository,
  );
  late final ProfileController _profileController = ProfileController(
    settingsRepository: widget.dependencies.settingsRepository,
    recoveryRepository: widget.dependencies.recoveryRepository,
  );

  int _selectedIndex = 0;
  bool _isForeground = true;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _syncPolling();
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _dashboardController.dispose();
    _monitorController.dispose();
    _roomsController.dispose();
    _recordingsController.dispose();
    _profileController.dispose();
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    _isForeground = state == AppLifecycleState.resumed;
    if (!_isForeground) {
      // Abort in-flight polling requests instead of leaving them hanging while
      // the app is in the background.
      _dashboardController.cancelInFlight();
      _monitorController.cancelInFlight();
      _roomsController.cancelInFlight();
      _recordingsController.cancelInFlight();
    }
    _syncPolling();
  }

  void _syncPolling() {
    final active = _isForeground;
    _dashboardController.setActive(active && _selectedIndex == 0);
    _monitorController.setActive(active && _selectedIndex == 1);
    _roomsController.setActive(active && _selectedIndex == 2);
    _recordingsController.setActive(active && _selectedIndex == 3);
  }

  void _openLogs() {
    Navigator.of(context).push(
      MaterialPageRoute<void>(
        builder: (_) => LogsPage(
          controller: LogsController(
            logsRepository: widget.dependencies.logsRepository,
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final sessionController = widget.dependencies.sessionController;
    final userName = sessionController.user?.displayName.isNotEmpty == true
        ? sessionController.user!.displayName
        : sessionController.user?.username ?? 'L';
    final userInitials = userName.isEmpty
        ? 'L'
        : userName.characters.first.toUpperCase();

    return Scaffold(
      body: SafeArea(
        top: true,
        bottom: false,
        child: IndexedStack(
          index: _selectedIndex,
          children: <Widget>[
            DashboardPage(
              controller: _dashboardController,
              userInitials: userInitials,
              onOpenLogs: _openLogs,
              onOpenProfile: () => setState(() => _selectedIndex = 4),
            ),
            MonitorPage(
              controller: _monitorController,
              userInitials: userInitials,
              onOpenLogs: _openLogs,
              onOpenProfile: () => setState(() => _selectedIndex = 4),
            ),
            RoomsPage(
              controller: _roomsController,
              userInitials: userInitials,
              onOpenLogs: _openLogs,
              onOpenProfile: () => setState(() => _selectedIndex = 4),
            ),
            RecordingsPage(
              controller: _recordingsController,
              userInitials: userInitials,
              onOpenLogs: _openLogs,
              onOpenProfile: () => setState(() => _selectedIndex = 4),
            ),
            ProfilePage(
              controller: _profileController,
              dependencies: widget.dependencies,
              userInitials: userInitials,
              onOpenLogs: _openLogs,
            ),
          ],
        ),
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: _selectedIndex,
        onDestinationSelected: (int index) {
          setState(() {
            _selectedIndex = index;
            _syncPolling();
          });
        },
        destinations: const <NavigationDestination>[
          NavigationDestination(
            icon: Icon(Icons.dashboard_rounded),
            label: '大盘',
          ),
          NavigationDestination(icon: Icon(Icons.radar_rounded), label: '监控'),
          NavigationDestination(
            icon: Icon(Icons.video_camera_back_rounded),
            label: '直播间',
          ),
          NavigationDestination(
            icon: Icon(Icons.folder_copy_rounded),
            label: '录像',
          ),
          NavigationDestination(icon: Icon(Icons.person_rounded), label: '我的'),
        ],
      ),
    );
  }
}
