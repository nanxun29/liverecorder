import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useSearch } from '@tanstack/react-router'
import { toast } from 'sonner'
import {
  ChevronDown,
  Copy,
  Download,
  ExternalLink,
  Loader2,
  MoreHorizontal,
  Plus,
  RefreshCw,
  SlidersHorizontal,
  Trash2,
  Upload,
  Video,
  X,
} from 'lucide-react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import { isTerminalStatus } from '@/api/operations'
import type { BatchLiveRoomsResult, LiveRoom } from '@/types'
import {
  availabilityLabelMap,
  currentRecordingStateLabelMap,
  formatAutoStartDecisionSummary,
  formatQualityLabel,
  outputFormatLabelMap,
  saveModeLabelMap,
  autoStartDecisionLabelMap
} from '@/types'
import { useIsMobile } from '@/hooks/use-mobile'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { useOperationsStore } from '@/stores/operations-store'
import { Main } from '@/components/layout/main'
import { MetricChips, PageHeader } from '@/components/page-header'
import { EmptyState } from '@/components/empty-state'
import { LoadErrorAlert } from '@/components/page-error-alert'
import { PaginationBar } from '@/components/pagination-bar'
import { PlatformMark } from '@/components/platform-mark'
import { SearchInput } from '@/components/search-input'
import { StatusBadge } from '@/components/status-badge'
import { OperationProgressCard } from '@/components/operation/operation-progress-card'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Avatar, AvatarFallback, AvatarImage } from '@/components/ui/avatar'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger
} from '@/components/ui/dropdown-menu'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetFooter,
  SheetHeader,
  SheetTitle
} from '@/components/ui/sheet'
import { Skeleton } from '@/components/ui/skeleton'
import { Switch } from '@/components/ui/switch'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow
} from '@/components/ui/table'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { formatDate, getFirstGrapheme } from '@/lib/format'
import {
  CreateRoomDialog,
  ImportRoomsDialog,
  StartRecordingDialog
} from './room-dialogs'
import { RoomSettingsDialog } from './room-settings-dialog'
import { formatPollingInterval, roomTitle } from './utils'

const AUTO_REFRESH_INTERVAL_MS = 15000
const MOBILE_PAGE_SIZE = 8

function roomAvailabilityLabel(room: LiveRoom) {
  return availabilityLabelMap[room.availabilityStatus] ?? '--'
}

function latestEventLabel(room: LiveRoom) {
  return formatAutoStartDecisionSummary(room.lastAutoStartDecisionCode, room.lastAutoStartDecisionSummary || '暂无事件')
}

function autoStartDecisionLabel(code?: string) {
  if (!code) return '未记录'
  return autoStartDecisionLabelMap[code] ?? code
}

function RoomAvatar({ room, size = 40 }: { room: LiveRoom; size?: number }) {
  const [failedUrl, setFailedUrl] = useState('')
  const url = room.avatarUrl || room.coverUrl || ''
  const source = room.anchorName?.trim() || room.title?.trim() || room.roomId
  const initial = getFirstGrapheme(source, '播').toUpperCase()
  const showImage = Boolean(url) && failedUrl !== url

  return (
    <Avatar style={{ width: size, height: size }} className='shrink-0'>
      {showImage && (
        <AvatarImage
          src={url}
          alt={room.anchorName || room.title || ''}
          loading='lazy'
          referrerPolicy='no-referrer'
          onError={() => setFailedUrl(url)}
        />
      )}
      <AvatarFallback>{initial}</AvatarFallback>
    </Avatar>
  )
}

function RoomStatusBadges({
  room,
  size = 'sm',
  isDeleting = false,
  isStarting = false,
  isRefreshing = false
}: {
  room: LiveRoom
  size?: 'sm' | 'md'
  isDeleting?: boolean
  isStarting?: boolean
  isRefreshing?: boolean
}) {
  const badgeSizeClass =
    size === 'md'
      ? 'h-6 gap-1 px-2 text-xs font-normal'
      : 'h-5 gap-1 px-1.5 text-[11px] font-normal'

  if (isDeleting) {
    return (
      <Badge
        variant='outline'
        className={`${badgeSizeClass} border-destructive/35 bg-destructive/10 text-destructive`}
      >
        <Loader2 className='size-3 animate-spin' />
        删除中…
      </Badge>
    )
  }

  if (isStarting) {
    return (
      <Badge
        variant='outline'
        className={`${badgeSizeClass} border-blue-500/35 bg-blue-500/10 text-blue-700 dark:text-blue-300`}
      >
        <Loader2 className='size-3 animate-spin' />
        启动中…
      </Badge>
    )
  }

  if (room.currentRecordingState === 2) {
    return (
      <>
        <StatusBadge
          size={size}
          label={currentRecordingStateLabelMap[2]}
          status={2}
          context='recording'
        />
        {isRefreshing && (
          <Badge
            variant='outline'
            className={`${badgeSizeClass} border-sky-500/35 bg-sky-500/10 text-sky-700 dark:text-sky-300`}
          >
            <Loader2 className='size-3 animate-spin' />
            检测中…
          </Badge>
        )}
      </>
    )
  }

  if (isRefreshing) {
    return (
      <Badge
        variant='outline'
        className={`${badgeSizeClass} border-sky-500/35 bg-sky-500/10 text-sky-700 dark:text-sky-300`}
      >
        <Loader2 className='size-3 animate-spin' />
        检测中…
      </Badge>
    )
  }

  if (!room.lastCheckedAt && room.availabilityStatus === 0 && room.isEnabled) {
    return (
      <Badge
        variant='outline'
        className={`${badgeSizeClass} border-sky-500/35 bg-sky-500/10 text-sky-700 dark:text-sky-300`}
      >
        <Loader2 className='size-3 animate-spin' />
        检测中
      </Badge>
    )
  }

  const showSecondaryRecording = room.currentRecordingState === 3

  return (
    <>
      <StatusBadge
        size={size}
        label={roomAvailabilityLabel(room)}
        status={room.availabilityStatus}
        context='availability'
      />
      {showSecondaryRecording && (
        <StatusBadge
          size={size}
          label={currentRecordingStateLabelMap[room.currentRecordingState]}
          status={room.currentRecordingState}
          context='recording'
        />
      )}
    </>
  )
}

function RoomTags({ room }: { room: LiveRoom }) {
  return (
    <>
      {room.isPinned && (
        <Badge variant='secondary' className='h-5 px-1.5 text-[11px] font-normal'>
          置顶
        </Badge>
      )}
      {room.isPriority && (
        <Badge
          variant='outline'
          className='h-5 border-amber-500/40 bg-amber-500/10 px-1.5 text-[11px] font-normal text-amber-700 dark:text-amber-400'
        >
          重点
        </Badge>
      )}
    </>
  )
}

function RoomBadges({
  room,
  isDeleting = false,
  isStarting = false,
  isRefreshing = false
}: {
  room: LiveRoom
  isDeleting?: boolean
  isStarting?: boolean
  isRefreshing?: boolean
}) {
  return (
    <div className='flex flex-wrap items-center gap-1.5'>
      <RoomStatusBadges
        room={room}
        size='md'
        isDeleting={isDeleting}
        isStarting={isStarting}
        isRefreshing={isRefreshing}
      />
      <PlatformMark name={room.platformName} />
      <RoomTags room={room} />
    </div>
  )
}

export function LiveRoomsPage() {
  const search = useSearch({ from: '/_authenticated/live-rooms' })
  const navigate = useNavigate()
  const isMobile = useIsMobile()
  const { submitJob } = useJobSubmission()
  const jobs = useOperationsStore((state) => state.jobs)
  const trackedIds = useOperationsStore((state) => state.trackedIds)

  const [rooms, setRooms] = useState<LiveRoom[]>([])
  const [loading, setLoading] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [roomSearch, setRoomSearch] = useState('')
  const [roomState, setRoomState] = useState('all')
  const [roomPlatform, setRoomPlatform] = useState('all')
  const [mobileFiltersOpen, setMobileFiltersOpen] = useState(false)
  const [mobilePage, setMobilePage] = useState(1)
  const [selectedIds, setSelectedIds] = useState<string[]>([])
  const [togglingRoomIds, setTogglingRoomIds] = useState<Set<string>>(() => new Set())
  const [refreshingRoomIds, setRefreshingRoomIds] = useState<Set<string>>(() => new Set())
  const [startingRoomIds, setStartingRoomIds] = useState<Set<string>>(() => new Set())
  const [deletingRoomIds, setDeletingRoomIds] = useState<Set<string>>(() => new Set())
  const [batchAction, setBatchAction] = useState<'enable' | 'disable' | null>(null)
  const [exportLoading, setExportLoading] = useState(false)

  const [createOpen, setCreateOpen] = useState(false)
  const [importOpen, setImportOpen] = useState(false)
  const [recordRoom, setRecordRoom] = useState<LiveRoom | null>(null)
  const [settingsRoom, setSettingsRoom] = useState<LiveRoom | null>(null)
  const [detailRoomId, setDetailRoomId] = useState<string | null>(null)
  const [detailOpen, setDetailOpen] = useState(false)
  const [deleteTarget, setDeleteTarget] = useState<{ room: LiveRoom | null; ids: string[] } | null>(null)
  const [deleteFiles, setDeleteFiles] = useState(false)
  const [deleting, setDeleting] = useState(false)

  const batchLoading = batchAction !== null

  const detailRoom = useMemo(
    () => (detailRoomId ? rooms.find((item) => item.id === detailRoomId) ?? null : null),
    [detailRoomId, rooms]
  )

  const busyRef = useRef(false)
  busyRef.current =
    loading ||
    createOpen ||
    importOpen ||
    Boolean(recordRoom) ||
    Boolean(settingsRoom) ||
    Boolean(deleteTarget) ||
    batchLoading ||
    exportLoading ||
    togglingRoomIds.size > 0 ||
    deleting

  const loadRooms = useCallback(async () => {
    setLoading(true)
    setLoadError('')
    try {
      const { data } = await apiClient.get<LiveRoom[]>('/live-rooms')
      setRooms(data)
    } catch (error) {
      setLoadError(getApiErrorMessage(error, '直播间列表加载失败，请稍后重试'))
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void loadRooms()
  }, [loadRooms])

  useEffect(() => {
    void useOperationsStore.getState().resumeTracked()
  }, [])

  useEffect(() => {
    if (search.action === 'create') {
      setCreateOpen(true)
      void navigate({ to: '/live-rooms', search: {}, replace: true })
    }
  }, [search.action, navigate])

  useEffect(() => {
    if (search.q) {
      setRoomSearch(search.q)
      void navigate({ to: '/live-rooms', search: {}, replace: true })
    }
  }, [search.q, navigate])

  useEffect(() => {
    const timer = window.setInterval(() => {
      if (document.hidden || busyRef.current) return
      apiClient
        .get<LiveRoom[]>('/live-rooms')
        .then(({ data }) => {
          setRooms(data)
          setLoadError('')
        })
        .catch(() => {
          // Keep the current view stable; the background poller will try again.
        })
    }, AUTO_REFRESH_INTERVAL_MS)
    return () => window.clearInterval(timer)
  }, [])

  useEffect(() => {
    const onVisibility = () => {
      if (document.hidden || busyRef.current) return
      apiClient
        .get<LiveRoom[]>('/live-rooms')
        .then(({ data }) => setRooms(data))
        .catch(() => undefined)
    }
    document.addEventListener('visibilitychange', onVisibility)
    return () => document.removeEventListener('visibilitychange', onVisibility)
  }, [])

  const hasPendingInitialProbe = useMemo(
    () => rooms.some((room) => !room.lastCheckedAt && room.availabilityStatus === 0 && room.isEnabled),
    [rooms]
  )

  useEffect(() => {
    if (!hasPendingInitialProbe) return
    let attempts = 0
    const timer = window.setInterval(() => {
      attempts += 1
      if (attempts > 10) {
        window.clearInterval(timer)
        return
      }
      if (document.hidden || busyRef.current) return
      apiClient
        .get<LiveRoom[]>('/live-rooms')
        .then(({ data }) => setRooms(data))
        .catch(() => undefined)
    }, 3000)
    return () => window.clearInterval(timer)
  }, [hasPendingInitialProbe])

  // 运行中的任务由顶部全局进度条统一展示，这里只保留已结束的任务供用户收起。
  const recentTrackedJobs = useMemo(() => {
    return trackedIds
      .map((id) => jobs[id])
      .filter((job) => Boolean(job) && isTerminalStatus(job.status))
      .sort((a, b) => (b.createdAt ?? '').localeCompare(a.createdAt ?? ''))
      .slice(0, 5)
  }, [jobs, trackedIds])

  const platformOptions = useMemo(() => {
    const set = new Set<string>()
    for (const room of rooms) {
      const name = room.platformName?.trim()
      if (name) set.add(name)
    }
    return Array.from(set)
  }, [rooms])

  const filteredRooms = useMemo(() => {
    const keyword = roomSearch.trim().toLowerCase()
    return rooms.filter((room) => {
      const matchesKeyword =
        !keyword ||
        [room.title, room.anchorName, room.alias, room.roomId, room.platformName].some((value) =>
          String(value || '').toLowerCase().includes(keyword)
        )
      const matchesState =
        roomState === 'all' ||
        (roomState === 'live' && room.availabilityStatus === 2) ||
        (roomState === 'recording' && room.currentRecordingState === 2) ||
        (roomState === 'enabled' && room.isEnabled) ||
        (roomState === 'disabled' && !room.isEnabled)
      const matchesPlatform =
        roomPlatform === 'all' || room.platformName?.trim() === roomPlatform
      return matchesKeyword && matchesState && matchesPlatform
    })
  }, [rooms, roomSearch, roomState, roomPlatform])

  useEffect(() => {
    setMobilePage(1)
  }, [roomSearch, roomState, roomPlatform])

  const mobilePageCount = Math.max(1, Math.ceil(filteredRooms.length / MOBILE_PAGE_SIZE))
  const safeMobilePage = Math.min(mobilePage, mobilePageCount)
  const paginatedMobileRooms = filteredRooms.slice(
    (safeMobilePage - 1) * MOBILE_PAGE_SIZE,
    safeMobilePage * MOBILE_PAGE_SIZE
  )

  const stats = useMemo(
    () => ({
      live: rooms.filter((item) => item.availabilityStatus === 2).length,
      recording: rooms.filter((item) => item.currentRecordingState === 2).length,
      enabled: rooms.filter((item) => item.isEnabled).length,
      priority: rooms.filter((item) => item.isPriority).length
    }),
    [rooms]
  )

  useEffect(() => {
    setSelectedIds((prev) => {
      const validIds = new Set(filteredRooms.map((room) => room.id))
      const next = prev.filter((id) => validIds.has(id))
      return next.length === prev.length ? prev : next
    })
  }, [filteredRooms])

  const selectedRooms = useMemo(
    () => filteredRooms.filter((room) => selectedIds.includes(room.id)),
    [filteredRooms, selectedIds]
  )
  const allFilteredSelected =
    filteredRooms.length > 0 && filteredRooms.every((room) => selectedIds.includes(room.id))

  const toggleSelectAll = () => {
    if (allFilteredSelected) {
      setSelectedIds((prev) => prev.filter((id) => !filteredRooms.some((room) => room.id === id)))
    } else {
      setSelectedIds((prev) => [
        ...prev,
        ...filteredRooms.filter((room) => !prev.includes(room.id)).map((room) => room.id)
      ])
    }
  }

  const toggleSelect = (id: string) => {
    setSelectedIds((prev) =>
      prev.includes(id) ? prev.filter((item) => item !== id) : [...prev, id]
    )
  }

  const clearFilters = () => {
    setRoomSearch('')
    setRoomState('all')
    setRoomPlatform('all')
  }

  const hasActiveFilters =
    roomSearch.trim() !== '' || roomState !== 'all' || roomPlatform !== 'all'

  const setRoomEnabled = async (room: LiveRoom, isEnabled: boolean) => {
    if (togglingRoomIds.has(room.id) || deletingRoomIds.has(room.id)) return
    const previousEnabled = room.isEnabled
    setTogglingRoomIds((prev) => {
      const next = new Set(prev)
      next.add(room.id)
      return next
    })
    setRooms((prev) =>
      prev.map((item) => (item.id === room.id ? { ...item, isEnabled } : item))
    )
    try {
      const { data } = await apiClient.put<LiveRoom>(`/live-rooms/${room.id}/enabled`, { isEnabled })
      setRooms((prev) => prev.map((item) => (item.id === data.id ? data : item)))
      toast.success(isEnabled ? '直播间已启用' : '直播间已停用')
    } catch (error) {
      setRooms((prev) =>
        prev.map((item) => (item.id === room.id ? { ...item, isEnabled: previousEnabled } : item))
      )
      toast.error(getApiErrorMessage(error, '切换启用状态失败，请稍后重试'))
    } finally {
      setTogglingRoomIds((prev) => {
        const next = new Set(prev)
        next.delete(room.id)
        return next
      })
    }
  }

  const handleRefreshRoom = async (room: LiveRoom) => {
    if (refreshingRoomIds.has(room.id) || deletingRoomIds.has(room.id)) return
    setRefreshingRoomIds((prev) => {
      const next = new Set(prev)
      next.add(room.id)
      return next
    })
    const job = await submitJob(`/live-rooms/${room.id}/refresh`, undefined, {
      successMessage: '已提交检测直播间状态任务',
      onSettled: () => {
        setRefreshingRoomIds((prev) => {
          const next = new Set(prev)
          next.delete(room.id)
          return next
        })
        void loadRooms()
      }
    })
    if (!job || isTerminalStatus(job.status)) {
      setRefreshingRoomIds((prev) => {
        const next = new Set(prev)
        next.delete(room.id)
        return next
      })
      if (job) {
        void loadRooms()
      }
    }
  }

  const handleStartRecording = async (
    room: LiveRoom,
    payload: { preferredQuality: string; outputFormat: number }
  ) => {
    const job = await submitJob(
      '/record-tasks/start',
      {
        liveRoomId: room.id,
        preferredQuality: payload.preferredQuality,
        outputFormat: payload.outputFormat
      },
      {
        successMessage: '已提交启动录制任务',
        onSettled: () => {
          setStartingRoomIds((prev) => {
            const next = new Set(prev)
            next.delete(room.id)
            return next
          })
          void loadRooms()
        }
      }
    )
    if (job) {
      if (!isTerminalStatus(job.status)) {
        setStartingRoomIds((prev) => {
          const next = new Set(prev)
          next.add(room.id)
          return next
        })
      } else {
        void loadRooms()
      }
    }
    return job
  }

  const copyRoomLink = async (room: LiveRoom) => {
    const url = room.originalLiveRoomUrl || room.sourceUrl
    try {
      await navigator.clipboard.writeText(url)
      toast.success('直播间链接已复制')
    } catch {
      toast.error('复制链接失败，请手动复制')
    }
  }

  const openOriginalRoom = (room: LiveRoom) => {
    window.open(room.originalLiveRoomUrl || room.sourceUrl, '_blank', 'noopener,noreferrer')
  }

  const exportRooms = async () => {
    setExportLoading(true)
    try {
      const { data } = await apiClient.get<Blob>('/live-rooms/export', { responseType: 'blob' })
      const blob = data instanceof Blob ? data : new Blob([data], { type: 'text/plain;charset=utf-8' })
      const downloadUrl = URL.createObjectURL(blob)
      const link = document.createElement('a')
      link.href = downloadUrl
      link.download = `live-rooms-${new Date().toISOString().replace(/[-:T]/g, '').slice(0, 14)}.txt`
      document.body.appendChild(link)
      link.click()
      link.remove()
      URL.revokeObjectURL(downloadUrl)
      toast.success('直播间列表已导出')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '导出直播间列表失败，请稍后重试'))
    } finally {
      setExportLoading(false)
    }
  }

  const batchSetRoomsEnabled = async (isEnabled: boolean) => {
    const targetIds = selectedRooms.map((room) => room.id)
    if (targetIds.length === 0) {
      toast.warning('请先选择直播间')
      return
    }
    setBatchAction(isEnabled ? 'enable' : 'disable')
    try {
      const { data } = await apiClient.post<BatchLiveRoomsResult>('/live-rooms/batch/enabled', {
        liveRoomIds: targetIds,
        isEnabled
      })
      const summary = `${isEnabled ? '启用' : '停用'}完成：成功 ${data.successCount} 个，失败 ${data.failedCount} 个`
      if (data.failedCount > 0) {
        toast.warning(summary)
      } else {
        toast.success(summary)
      }
      setSelectedIds([])
      await loadRooms()
    } catch (error) {
      toast.error(getApiErrorMessage(error, '批量操作失败，请稍后重试'))
    } finally {
      setBatchAction(null)
    }
  }

  const openSingleDelete = (room: LiveRoom) => {
    if (deletingRoomIds.has(room.id)) return
    setDeleteFiles(false)
    setDeleteTarget({ room, ids: [] })
  }

  const openBatchDelete = () => {
    if (selectedRooms.length === 0) {
      toast.warning('请先选择直播间')
      return
    }
    setDeleteFiles(false)
    setDeleteTarget({ room: null, ids: selectedRooms.map((room) => room.id) })
  }

  const confirmDelete = async () => {
    if (!deleteTarget || deleting) return
    const targetIds = deleteTarget.room ? [deleteTarget.room.id] : deleteTarget.ids
    const shouldDeleteFiles = deleteFiles
    setDeleting(true)
    try {
      const onSettled = () => {
        setDeletingRoomIds((prev) => {
          const next = new Set(prev)
          for (const id of targetIds) next.delete(id)
          return next
        })
        void loadRooms()
      }

      const job = deleteTarget.room
        ? await submitJob(`/live-rooms/${deleteTarget.room.id}`, undefined, {
            method: 'delete',
            params: { deleteFiles: shouldDeleteFiles },
            successMessage: '已提交删除直播间任务',
            onSettled
          })
        : await submitJob(
            '/live-rooms/batch/delete',
            { liveRoomIds: deleteTarget.ids, deleteFiles: shouldDeleteFiles },
            {
              successMessage: '已提交批量删除直播间任务',
              onSettled
            }
          )

      if (job !== null) {
        if (!isTerminalStatus(job.status)) {
          setDeletingRoomIds((prev) => {
            const next = new Set(prev)
            for (const id of targetIds) next.add(id)
            return next
          })
        } else {
          void loadRooms()
        }
        if (detailRoomId && targetIds.includes(detailRoomId)) {
          setDetailOpen(false)
        }
        setDeleteTarget(null)
        setDeleteFiles(false)
        setSelectedIds([])
      }
    } finally {
      setDeleting(false)
    }
  }

  const openRecordDialog = (room: LiveRoom) => {
    if (room.currentRecordingState === 2) {
      toast.info('该直播间当前正在录制中')
      return
    }
    if (startingRoomIds.has(room.id) || deletingRoomIds.has(room.id)) return
    setRecordRoom(room)
  }

  const openDetail = (room: LiveRoom) => {
    setDetailRoomId(room.id)
    setDetailOpen(true)
  }

  const renderActionsMenu = (room: LiveRoom) => {
    const isDeletingRoom = deletingRoomIds.has(room.id)
    const isStartingRoom = startingRoomIds.has(room.id)
    const isRefreshingRoom = refreshingRoomIds.has(room.id)

    return (
      <DropdownMenu>
        <Tooltip>
          <TooltipTrigger asChild>
            <DropdownMenuTrigger asChild>
              <Button variant='ghost' size='icon-sm' aria-label='更多操作' disabled={isDeletingRoom}>
                <MoreHorizontal />
              </Button>
            </DropdownMenuTrigger>
          </TooltipTrigger>
          <TooltipContent>更多操作</TooltipContent>
        </Tooltip>
        <DropdownMenuContent align='end'>
          <DropdownMenuItem
            disabled={room.currentRecordingState === 2 || isStartingRoom || isDeletingRoom}
            onClick={() => openRecordDialog(room)}
          >
            <Video />
            开始录制
          </DropdownMenuItem>
          <DropdownMenuItem
            disabled={isRefreshingRoom || isDeletingRoom}
            onClick={() => void handleRefreshRoom(room)}
          >
            <RefreshCw className={isRefreshingRoom ? 'animate-spin' : undefined} />
            刷新状态
          </DropdownMenuItem>
          <DropdownMenuItem disabled={isDeletingRoom} onClick={() => setSettingsRoom(room)}>
            <SlidersHorizontal />
            直播间配置
          </DropdownMenuItem>
          <DropdownMenuItem onClick={() => void copyRoomLink(room)}>
            <Copy />
            复制链接
          </DropdownMenuItem>
          <DropdownMenuItem onClick={() => openOriginalRoom(room)}>
            <ExternalLink />
            打开原直播间
          </DropdownMenuItem>
          <DropdownMenuSeparator />
          <DropdownMenuItem
            variant='destructive'
            disabled={isDeletingRoom}
            onClick={() => openSingleDelete(room)}
          >
            <Trash2 />
            删除
          </DropdownMenuItem>
        </DropdownMenuContent>
      </DropdownMenu>
    )
  }

  const pageTitle = '直播间'
  const mobileFilterBadgeCount =
    (roomState !== 'all' ? 1 : 0) + (roomPlatform !== 'all' ? 1 : 0)

  return (
    <Main className='space-y-4 sm:space-y-6'>
      <PageHeader
        title={pageTitle}
        actions={
          <>
            <Button
              variant='outline'
              className='size-8 px-0 sm:h-9 sm:w-auto sm:px-3'
              onClick={() => void loadRooms()}
              disabled={loading}
            >
              <RefreshCw className={loading ? 'size-4 animate-spin' : 'size-4'} />
              <span className='sr-only sm:not-sr-only'>刷新</span>
            </Button>
            <DropdownMenu>
              <DropdownMenuTrigger asChild>
                <Button
                  variant='outline'
                  className='size-8 px-0 sm:hidden'
                  aria-label='导入或导出'
                >
                  <MoreHorizontal className='size-4' />
                </Button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align='end'>
                <DropdownMenuItem onClick={() => setImportOpen(true)}>
                  <Upload className='size-4' />
                  批量导入
                </DropdownMenuItem>
                <DropdownMenuItem disabled={exportLoading} onClick={() => void exportRooms()}>
                  {exportLoading ? (
                    <Loader2 className='size-4 animate-spin' />
                  ) : (
                    <Download className='size-4' />
                  )}
                  导出列表
                </DropdownMenuItem>
              </DropdownMenuContent>
            </DropdownMenu>
            <Button
              variant='outline'
              className='hidden sm:inline-flex'
              onClick={() => setImportOpen(true)}
            >
              <Upload />
              批量导入
            </Button>
            <Button
              variant='outline'
              className='hidden sm:inline-flex'
              disabled={exportLoading}
              onClick={() => void exportRooms()}
            >
              {exportLoading ? <Loader2 className='animate-spin' /> : <Download />}
              导出
            </Button>
            <Button
              className='h-8 px-2.5 sm:h-9 sm:px-3'
              aria-label='新增直播间'
              onClick={() => setCreateOpen(true)}
            >
              <Plus />
              <span>
                新增<span className='hidden sm:inline'>直播间</span>
              </span>
            </Button>
          </>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={() => void loadRooms()}
          retrying={loading}
        />
      )}

      {recentTrackedJobs.length > 0 && (
        <div className='space-y-2'>
          {recentTrackedJobs.map((job) => (
            <OperationProgressCard key={job.id} job={job} dismissible />
          ))}
        </div>
      )}

      <Card className='gap-0 overflow-hidden py-0'>
        <div className='flex flex-col gap-2.5 border-b px-3 py-2.5 sm:gap-3 sm:px-5 sm:py-4 lg:flex-row lg:items-center'>
          <div className='flex flex-1 flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center'>
            <div className='flex items-center gap-1.5 sm:w-72'>
              <SearchInput
                value={roomSearch}
                onChange={setRoomSearch}
                placeholder='搜索直播间、主播或房间号'
                className='min-w-0 flex-1'
              />
              <Button
                type='button'
                variant={mobileFiltersOpen || mobileFilterBadgeCount > 0 ? 'secondary' : 'outline'}
                className='h-9 shrink-0 gap-1 px-2.5 sm:hidden'
                onClick={() => setMobileFiltersOpen((prev) => !prev)}
                aria-expanded={mobileFiltersOpen}
              >
                筛选
                {mobileFilterBadgeCount > 0 && (
                  <span className='inline-flex size-4 items-center justify-center rounded-full bg-primary text-[11px] font-semibold text-primary-foreground'>
                    {mobileFilterBadgeCount}
                  </span>
                )}
                <ChevronDown
                  className={`size-3.5 transition-transform ${mobileFiltersOpen ? 'rotate-180' : ''}`}
                />
              </Button>
            </div>
            <div
              className={`${mobileFiltersOpen ? 'flex' : 'hidden'} flex-wrap items-center gap-2 sm:flex`}
            >
              <Select value={roomState} onValueChange={setRoomState}>
                <SelectTrigger className='min-w-[120px] flex-1 sm:w-[128px] sm:flex-none' aria-label='直播间状态筛选'>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value='all'>全部状态</SelectItem>
                  <SelectItem value='live'>直播中</SelectItem>
                  <SelectItem value='recording'>正在录制</SelectItem>
                  <SelectItem value='enabled'>已启用</SelectItem>
                  <SelectItem value='disabled'>已停用</SelectItem>
                </SelectContent>
              </Select>
              {platformOptions.length > 0 && (
                <Select value={roomPlatform} onValueChange={setRoomPlatform}>
                  <SelectTrigger className='min-w-[120px] flex-1 sm:w-[128px] sm:flex-none' aria-label='直播平台筛选'>
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value='all'>全部平台</SelectItem>
                    {platformOptions.map((name) => (
                      <SelectItem key={name} value={name}>
                        {name}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              )}
              {hasActiveFilters && (
                <Button variant='ghost' onClick={clearFilters} className='px-2.5'>
                  重置
                  <X className='size-3.5' />
                </Button>
              )}
            </div>
          </div>

          <div
            className={`${mobileFiltersOpen ? 'flex' : 'hidden'} flex-wrap items-center gap-x-4 gap-y-2 sm:flex`}
          >
            <MetricChips
              items={[
                { label: '总计', value: rooms.length },
                { label: '直播中', value: stats.live, tone: 'green' },
                { label: '录制中', value: stats.recording, tone: 'blue' },
                { label: '已启用', value: stats.enabled },
                { label: '重点', value: stats.priority }
              ]}
            />
            {!isMobile && selectedRooms.length > 0 && (
              <div className='flex flex-wrap items-center gap-1.5 rounded-lg border bg-muted/40 py-1 ps-2.5 pe-1'>
                <span className='text-xs text-muted-foreground'>
                  已选 <strong className='text-foreground'>{selectedRooms.length}</strong>
                </span>
                <Button
                  size='sm'
                  variant='ghost'
                  className='h-7 px-2'
                  disabled={batchLoading}
                  onClick={() => void batchSetRoomsEnabled(true)}
                >
                  {batchAction === 'enable' && <Loader2 className='size-3.5 animate-spin' />}
                  启用
                </Button>
                <Button
                  size='sm'
                  variant='ghost'
                  className='h-7 px-2'
                  disabled={batchLoading}
                  onClick={() => void batchSetRoomsEnabled(false)}
                >
                  {batchAction === 'disable' && <Loader2 className='size-3.5 animate-spin' />}
                  停用
                </Button>
                <Button
                  size='sm'
                  variant='ghost'
                  className='h-7 px-2 text-destructive hover:text-destructive'
                  disabled={batchLoading}
                  onClick={openBatchDelete}
                >
                  删除
                </Button>
              </div>
            )}
          </div>
        </div>

        {loading && rooms.length === 0 ? (
          <div className='space-y-2 p-4'>
            {Array.from({ length: 6 }).map((_, index) => (
              <Skeleton key={index} className='h-14 rounded-lg' />
            ))}
          </div>
        ) : filteredRooms.length === 0 ? (
          <div className='p-4'>
            <EmptyState
              title={rooms.length === 0 ? '尚未添加直播间' : '没有匹配的直播间'}
              actionText={rooms.length === 0 ? '新增直播间' : '清除筛选'}
              onAction={rooms.length === 0 ? () => setCreateOpen(true) : () => clearFilters()}
            />
          </div>
        ) : isMobile ? (
          <div className='space-y-3 p-4'>
            {paginatedMobileRooms.map((room) => {
              const isDeletingRoom = deletingRoomIds.has(room.id)
              const isStartingRoom = startingRoomIds.has(room.id)
              const isRefreshingRoom = refreshingRoomIds.has(room.id)

              return (
                <article
                  key={room.id}
                  className={`room-card min-w-0 overflow-hidden rounded-xl border bg-card p-3.5 sm:p-4${isDeletingRoom ? ' opacity-60' : ''}`}
                >
                  <div className='flex items-start gap-3'>
                    <RoomAvatar room={room} size={44} />
                    <div className='min-w-0 flex-1'>
                      <div className='truncate text-sm font-semibold'>{roomTitle(room)}</div>
                      <div className='truncate text-xs text-muted-foreground'>
                        {room.anchorName || '未知主播'} · {room.roomId}
                      </div>
                    </div>
                    <Switch
                      checked={room.isEnabled}
                      disabled={togglingRoomIds.has(room.id) || isDeletingRoom}
                      onCheckedChange={(checked) => void setRoomEnabled(room, checked)}
                      aria-label='录制开关'
                    />
                  </div>

                  <div className='mt-3 flex flex-wrap items-center gap-1.5'>
                    <RoomBadges
                      room={room}
                      isDeleting={isDeletingRoom}
                      isStarting={isStartingRoom}
                      isRefreshing={isRefreshingRoom}
                    />
                  </div>

                  <dl className='mt-3 grid grid-cols-2 gap-x-3 gap-y-2 rounded-lg bg-muted/40 p-3 text-xs'>
                    <div className='min-w-0'>
                      <dt className='text-muted-foreground'>最近事件</dt>
                      <dd className='mt-0.5 truncate' title={latestEventLabel(room)}>
                        {latestEventLabel(room)}
                      </dd>
                    </div>
                    <div className='min-w-0'>
                      <dt className='text-muted-foreground'>最近巡检</dt>
                      <dd className='mt-0.5'>{formatDate(room.lastCheckedAt)}</dd>
                    </div>
                    <div className='min-w-0'>
                      <dt className='text-muted-foreground'>检测间隔</dt>
                      <dd className='mt-0.5'>
                        {formatPollingInterval(room.pollingIntervalSecondsOverride)}
                      </dd>
                    </div>
                    <div className='min-w-0'>
                      <dt className='text-muted-foreground'>房间配置</dt>
                      <dd className='mt-0.5 truncate'>
                        {formatQualityLabel(room.effectiveSettings.preferredQuality)} ·{' '}
                        {outputFormatLabelMap[room.effectiveSettings.outputFormat]} ·{' '}
                        {saveModeLabelMap[room.effectiveSettings.saveMode]}
                      </dd>
                    </div>
                  </dl>

                  <div className='mt-3 flex items-center gap-2'>
                    <Button
                      size='sm'
                      className='flex-1'
                      disabled={isDeletingRoom}
                      onClick={() => openDetail(room)}
                    >
                      查看详情
                    </Button>
                    {renderActionsMenu(room)}
                  </div>
                </article>
              )
            })}

            {mobilePageCount > 1 && (
              <div className='mobile-room-pagination pt-1'>
                <PaginationBar
                  page={safeMobilePage}
                  totalPages={mobilePageCount}
                  onPageChange={setMobilePage}
                />
              </div>
            )}
          </div>
        ) : (
          <div className='overflow-x-auto'>
            <Table className='w-full min-w-[900px] table-fixed'>
              <TableHeader>
                <TableRow className='bg-muted/30 hover:bg-muted/30'>
                  <TableHead className='w-10 ps-4'>
                    <Checkbox
                      aria-label='全选直播间'
                      checked={
                        allFilteredSelected
                          ? true
                          : filteredRooms.some((room) => selectedIds.includes(room.id))
                            ? 'indeterminate'
                            : false
                      }
                      onCheckedChange={toggleSelectAll}
                    />
                  </TableHead>
                  <TableHead className='w-[26%]'>直播间</TableHead>
                  <TableHead className='w-[16%]'>状态</TableHead>
                  <TableHead className='w-[24%]'>最近事件</TableHead>
                  <TableHead className='w-[140px]'>最近巡检</TableHead>
                  <TableHead className='w-[70px]'>启用</TableHead>
                  <TableHead className='w-[116px] pe-4 text-right'>操作</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {filteredRooms.map((room) => {
                  const isDeletingRoom = deletingRoomIds.has(room.id)
                  const isStartingRoom = startingRoomIds.has(room.id)
                  const isRefreshingRoom = refreshingRoomIds.has(room.id)

                  return (
                    <TableRow key={room.id} className={isDeletingRoom ? 'group opacity-60' : 'group'}>
                      <TableCell className='ps-4'>
                        <Checkbox
                          aria-label={`选择 ${roomTitle(room)}`}
                          checked={selectedIds.includes(room.id)}
                          disabled={isDeletingRoom}
                          onCheckedChange={() => toggleSelect(room.id)}
                        />
                      </TableCell>
                      <TableCell>
                        <div className='flex items-center gap-3'>
                          <RoomAvatar room={room} size={40} />
                          <div className='min-w-0'>
                            <div className='flex items-center gap-1.5'>
                              <span className='truncate text-sm font-medium'>{roomTitle(room)}</span>
                              <RoomTags room={room} />
                            </div>
                            <div className='mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-0.5 text-xs text-muted-foreground'>
                              <span>{room.anchorName || '未知主播'}</span>
                              <span className='inline-flex items-center gap-1'>
                                <PlatformMark name={room.platformName} showLabel={false} />
                                <span className='font-mono'>{room.roomId || '--'}</span>
                              </span>
                              <span>{formatPollingInterval(room.pollingIntervalSecondsOverride)}</span>
                            </div>
                          </div>
                        </div>
                      </TableCell>
                      <TableCell className='whitespace-nowrap'>
                        <div className='flex flex-wrap items-center gap-1'>
                          <RoomStatusBadges
                            room={room}
                            size='sm'
                            isDeleting={isDeletingRoom}
                            isStarting={isStartingRoom}
                            isRefreshing={isRefreshingRoom}
                          />
                        </div>
                      </TableCell>
                      <TableCell>
                        <div className='min-w-0'>
                          <div className='truncate text-[13px]' title={latestEventLabel(room)}>
                            {latestEventLabel(room)}
                          </div>
                          <div className='mt-1 flex flex-wrap items-center gap-2 text-xs text-muted-foreground'>
                            <StatusBadge
                              size='sm'
                              label={autoStartDecisionLabel(room.lastAutoStartDecisionCode)}
                              status={room.lastAutoStartDecisionCode || 'unknown'}
                            />
                            <span className='whitespace-nowrap'>{formatDate(room.lastAutoStartDecisionAt)}</span>
                          </div>
                        </div>
                      </TableCell>
                      <TableCell className='text-xs whitespace-nowrap text-muted-foreground'>
                        {formatDate(room.lastCheckedAt)}
                      </TableCell>
                      <TableCell className='whitespace-nowrap'>
                        <Tooltip>
                          <TooltipTrigger asChild>
                            <span className='inline-flex'>
                              <Switch
                                checked={room.isEnabled}
                                disabled={togglingRoomIds.has(room.id) || isDeletingRoom}
                                onCheckedChange={(checked) => void setRoomEnabled(room, checked)}
                                aria-label={`切换 ${roomTitle(room)} 录制开关`}
                              />
                            </span>
                          </TooltipTrigger>
                          <TooltipContent>
                            {room.isEnabled ? '已启用自动巡检，点击停用' : '已停用，点击启用'}
                          </TooltipContent>
                        </Tooltip>
                      </TableCell>
                      <TableCell className='pe-4 whitespace-nowrap'>
                        <div className='flex items-center justify-end gap-1'>
                          <Button
                            size='sm'
                            variant='outline'
                            disabled={isDeletingRoom}
                            onClick={() => openDetail(room)}
                          >
                            查看
                          </Button>
                          {renderActionsMenu(room)}
                        </div>
                      </TableCell>
                    </TableRow>
                  )
                })}
              </TableBody>
            </Table>
          </div>
        )}
      </Card>

      <Sheet open={detailOpen} onOpenChange={setDetailOpen}>
        <SheetContent side='right' className='right-drawer flex w-full flex-col gap-0 p-0 sm:max-w-[480px]'>
          <SheetHeader className='border-b px-5 py-4 text-start'>
            <div className='flex items-start gap-3 pe-8'>
              {detailRoom && <RoomAvatar room={detailRoom} size={48} />}
              <div className='min-w-0 flex-1'>
                <SheetTitle className='truncate text-base'>
                  {detailRoom ? roomTitle(detailRoom) : '直播间详情'}
                </SheetTitle>
                <SheetDescription className='mt-0.5 truncate'>
                  {detailRoom
                    ? `${detailRoom.anchorName || '未知主播'} · ${detailRoom.platformName || '--'} · ${detailRoom.roomId || '--'}`
                    : ''}
                </SheetDescription>
              </div>
            </div>
          </SheetHeader>

          {detailRoom && (
            <div className='right-drawer__body flex-1 space-y-6 overflow-y-auto px-5 py-5'>
              <RoomBadges
                room={detailRoom}
                isDeleting={deletingRoomIds.has(detailRoom.id)}
                isStarting={startingRoomIds.has(detailRoom.id)}
                isRefreshing={refreshingRoomIds.has(detailRoom.id)}
              />

              <section className='space-y-2'>
                <h3 className='text-xs font-medium text-muted-foreground'>巡检与事件</h3>
                <dl className='detail-panel__descriptions overflow-hidden rounded-xl border text-sm'>
                  <div className='flex gap-3 border-b px-3.5 py-2.5'>
                    <dt className='w-20 shrink-0 text-xs text-muted-foreground'>最近事件</dt>
                    <dd className='min-w-0 flex-1 text-[13px] break-words'>
                      {latestEventLabel(detailRoom)}
                    </dd>
                  </div>
                  <div className='flex gap-3 border-b px-3.5 py-2.5'>
                    <dt className='w-20 shrink-0 text-xs text-muted-foreground'>最近巡检</dt>
                    <dd className='min-w-0 flex-1 text-[13px]'>
                      {formatDate(detailRoom.lastCheckedAt)}
                    </dd>
                  </div>
                  <div className='flex gap-3 border-b px-3.5 py-2.5'>
                    <dt className='w-20 shrink-0 text-xs text-muted-foreground'>自动开录</dt>
                    <dd className='min-w-0 flex-1 space-y-1'>
                      <StatusBadge
                        size='sm'
                        label={autoStartDecisionLabel(detailRoom.lastAutoStartDecisionCode)}
                        status={detailRoom.lastAutoStartDecisionCode || 'unknown'}
                      />
                      <p className='text-xs leading-relaxed text-muted-foreground'>
                        {detailRoom.lastAutoStartDecisionDetail || '暂无详情'}
                      </p>
                    </dd>
                  </div>
                  <div className='flex gap-3 px-3.5 py-2.5'>
                    <dt className='w-20 shrink-0 text-xs text-muted-foreground'>直播地址</dt>
                    <dd className='min-w-0 flex-1'>
                      <span className='block truncate font-mono text-xs text-muted-foreground'>
                        {detailRoom.originalLiveRoomUrl || detailRoom.sourceUrl || '--'}
                      </span>
                      <div className='mt-1.5 flex items-center gap-1'>
                        <Button
                          size='sm'
                          variant='ghost'
                          className='h-7 px-2 text-xs'
                          onClick={() => void copyRoomLink(detailRoom)}
                        >
                          <Copy className='size-3.5' />
                          复制链接
                        </Button>
                        <Button
                          size='sm'
                          variant='ghost'
                          className='h-7 px-2 text-xs'
                          onClick={() => openOriginalRoom(detailRoom)}
                        >
                          <ExternalLink className='size-3.5' />
                          打开
                        </Button>
                      </div>
                    </dd>
                  </div>
                </dl>
              </section>

              <section className='space-y-2'>
                <h3 className='text-xs font-medium text-muted-foreground'>直播间配置</h3>
                <div className='grid grid-cols-2 gap-px overflow-hidden rounded-xl border bg-border text-sm'>
                  {[
                    ['画质', formatQualityLabel(detailRoom.effectiveSettings.preferredQuality)],
                    ['输出格式', outputFormatLabelMap[detailRoom.effectiveSettings.outputFormat]],
                    ['保存模式', saveModeLabelMap[detailRoom.effectiveSettings.saveMode]],
                    ['检测间隔', formatPollingInterval(detailRoom.pollingIntervalSecondsOverride)],
                    [
                      '弹幕录制',
                      detailRoom.effectiveSettings.enableDanmakuRecording ? '已开启' : '已关闭'
                    ],
                    ['单分片时长', `${detailRoom.effectiveSettings.segmentDurationMinutes} 分钟`]
                  ].map(([label, value]) => (
                    <div key={label} className='bg-card px-3.5 py-3'>
                      <div className='text-xs text-muted-foreground'>{label}</div>
                      <div className='mt-0.5 text-[13px] font-medium'>{value}</div>
                    </div>
                  ))}
                </div>
              </section>
            </div>
          )}

          <SheetFooter className='right-drawer__footer flex-row justify-end gap-2 border-t px-5 py-3.5'>
            <Button variant='ghost' onClick={() => setDetailOpen(false)}>
              关闭
            </Button>
            <Button
              variant='outline'
              disabled={!detailRoom || deletingRoomIds.has(detailRoom.id)}
              onClick={() => {
                if (detailRoom) setSettingsRoom(detailRoom)
              }}
            >
              配置
            </Button>
            <Button
              disabled={
                !detailRoom ||
                detailRoom.currentRecordingState === 2 ||
                startingRoomIds.has(detailRoom.id) ||
                deletingRoomIds.has(detailRoom.id)
              }
              onClick={() => {
                if (detailRoom) openRecordDialog(detailRoom)
              }}
            >
              开始录制
            </Button>
          </SheetFooter>
        </SheetContent>
      </Sheet>

      <CreateRoomDialog
        open={createOpen}
        onOpenChange={setCreateOpen}
        onCreated={loadRooms}
        onTracked={loadRooms}
      />
      <ImportRoomsDialog open={importOpen} onOpenChange={setImportOpen} onTracked={loadRooms} />
      <StartRecordingDialog
        open={Boolean(recordRoom)}
        onOpenChange={(open) => !open && setRecordRoom(null)}
        room={recordRoom}
        onStart={handleStartRecording}
      />
      <RoomSettingsDialog
        open={Boolean(settingsRoom)}
        onOpenChange={(open) => !open && setSettingsRoom(null)}
        room={settingsRoom}
        onSaved={(updated) => {
          setRooms((prev) => prev.map((item) => (item.id === updated.id ? updated : item)))
        }}
      />

      <ConfirmDialog
        open={Boolean(deleteTarget)}
        onOpenChange={(open) => {
          if (!open && !deleting) {
            setDeleteTarget(null)
            setDeleteFiles(false)
          }
        }}
        title={deleteTarget?.room ? '删除直播间' : '批量删除直播间'}
        desc={
          deleteTarget?.room
            ? `确认删除直播间 ${deleteTarget.room.roomId} 吗？`
            : `确认删除选中的 ${deleteTarget?.ids.length ?? 0} 个直播间吗？`
        }
        confirmText='确认删除'
        cancelBtnText='取消'
        destructive
        isLoading={deleting}
        handleConfirm={() => void confirmDelete()}
        className='sm:max-w-md'
      >
        <label
          htmlFor='delete-room-files'
          className='flex cursor-pointer items-center gap-2 rounded-lg border px-3 py-2.5 text-sm select-none'
        >
          <Checkbox
            id='delete-room-files'
            checked={deleteFiles}
            disabled={deleting}
            onCheckedChange={(checked) => setDeleteFiles(checked === true)}
          />
          <span>同时删除该房间本地录制文件</span>
        </label>
      </ConfirmDialog>
    </Main>
  )
}
