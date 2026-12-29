import {
  Activity,
  BarChart3,
  Film,
  FolderOpen,
  LayoutDashboard,
  Radio,
  RotateCcw,
  ScrollText,
  Settings,
  Upload,
} from 'lucide-react'
import { type SidebarData } from '../types'

export const sidebarData: SidebarData = {
  user: {
    name: '管理员',
    email: 'admin',
    avatar: '',
  },
  teams: [],
  navGroups: [
    {
      title: '监控录制',
      items: [
        {
          title: '运行中心',
          url: '/',
          icon: LayoutDashboard,
        },
        {
          title: '直播间',
          url: '/live-rooms',
          icon: Radio,
        },
        {
          title: '录制任务',
          url: '/record-tasks',
          activePrefixes: ['/record-tasks', '/record-sessions'],
          icon: Activity,
        },
        {
          title: '回顾日报',
          url: '/daily-reviews',
          icon: BarChart3,
        },
      ],
    },
    {
      title: '处理与归档',
      items: [
        {
          title: '转码任务',
          url: '/transcode-tasks',
          icon: Film,
        },
        {
          title: '上传任务',
          url: '/upload-tasks',
          icon: Upload,
        },
        {
          title: '录制目录',
          url: '/media-browser',
          icon: FolderOpen,
        },
      ],
    },
    {
      title: '运维与系统',
      items: [
        {
          title: '恢复中心',
          url: '/recovery',
          icon: RotateCcw,
        },
        {
          title: '系统日志',
          url: '/logs',
          icon: ScrollText,
        },
        {
          title: '系统设置',
          url: '/settings/recording',
          icon: Settings,
        },
      ],
    },
  ],
}
