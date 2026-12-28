import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useSearch } from '@tanstack/react-router'
import { toast } from 'sonner'
import {
  ChevronLeft,
  ChevronRight,
  Copy,
  Download,
  ExternalLink,
  Loader2,
  MoreHorizontal,
  Plus,
  RefreshCw,
  Search,
  Upload,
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
import { useOperationsStore } from '@/stores/operations-store'
import { Main } from '@/components/layout/main'
import { MetricChips, PageHeader } from '@/components/page-header'
import { EmptyState } from '@/components/empty-state'
import { PlatformMark } from '@/components/platform-mark'
import { StatusBadge } from '@/components/status-badge'
import { OperationProgressCard } from '@/components/operation/operation-progress-card'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Alert, AlertTitle } from '@/components/ui/alert'
import { Avatar, AvatarFallback, AvatarImage } from '@/components/ui/avatar'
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
import { Input } from '@/components/ui/input'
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
import {
  CreateRoomDialog,
  ImportRoomsDialog,
  StartRecordingDialog
} from './room-dialogs'
import { RoomSettingsDialog } from './room-settings-dialog'
import { formatDate, formatPollingInterval, roomTitle } from './utils'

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
  const initial = source.slice(0, 1).toUpperCase()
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

function RoomBadges({ room }: { room: LiveRoom }) {
  return (
    <div className='flex flex-wrap items-center gap-1.5'>
      <StatusBadge
        label={roomAvailabilityLabel(room)}
        status={room.availabilityStatus}
        context='availability'
      />
      <StatusBadge
        label={currentRecordingStateLabelMap[room.currentRecordingState]}
        status={room.currentRecordingState}
        context='recording'
      />
      <PlatformMark name={room.platformName} />
      {room.isPinned && <StatusBadge label='置顶' status='completed' size='sm' />}
      {room.isPriority && <StatusBadge label='重点' status='retrying' size='sm' />}
    </div>
  )
}

export function LiveRoomsPage() {
  const search = useSearch({ from: '/_authenticated/live-rooms' })
  const navigate = useNavigate()
  const isMobile = useIsMobile()
  const jobs = useOperationsStore((state) => state.jobs)
  const trackedIds = useOperationsStore((state) => state.trackedIds)

  const [rooms, setRooms] = useState<LiveRoom[]>([])
  const [loading, setLoading] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [roomSearch, setRoomSearch] = useState('')
  const [roomState, setRoomState] = useState('all')
  const [mobilePage, setMobilePage] = useState(1)
  const [selectedIds, setSelectedIds] = useState<string[]>([])
  const [togglingRoomId, setTogglingRoomId] = useState('')
  const [refreshingRoomId, setRefreshingRoomId] = useState<string | null>(null)
  const [batchLoading, setBatchLoading] = useState(false)
  const [exportLoading, setExportLoading] = useState(false)

  const [createOpen, setCreateOpen] = useState(false)
  const [importOpen, setImportOpen] = useState(false)
  const [recordRoom, setRecordRoom] = useState<LiveRoom | null>(null)
  const [settingsRoom, setSettingsRoom] = useState<LiveRoom | null>(null)
  const [detailRoom, setDetailRoom] = useState<LiveRoom | null>(null)
  const [detailOpen, setDetailOpen] = useState(false)
  const [deleteTarget, setDeleteTarget] = useState<{ room: LiveRoom | null; ids: string[] } | null>(null)
  const [deleting, setDeleting] = useState(false)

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
    Boolean(togglingRoomId) ||
    deleting ||
    Boolean(refreshingRoomId)

  const loadRooms = useCallback(async () => {
    setLoading(true)
    setLoadError('')
    try {
      const { data } = await apiClient.get<LiveRoom[]>('/live-rooms')
      setRooms(data)
    } catch (error) {
      setLoadError(getApiErrorMessage(error, '直播间列表加载失败，请稍后重试。'))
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

  // 运行中的任务由顶部全局进度条统一展示，这里只保留已结束的任务供用户收起。
  const recentTrackedJobs = useMemo(() => {
    return trackedIds
      .map((id) => jobs[id])
      .filter((job) => Boolean(job) && isTerminalStatus(job.status))
      .sort((a, b) => (b.createdAt ?? '').localeCompare(a.createdAt ?? ''))
      .slice(0, 5)
  }, [jobs, trackedIds])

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
      return matchesKeyword && matchesState
    })
  }, [rooms, roomSearch, roomState])

  useEffect(() => {
    setMobilePage(1)
  }, [roomSearch, roomState])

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

  const selectedRooms = selectedIds
    .map((id) => rooms.find((room) => room.id === id))
    .filter((room): room is LiveRoom => Boolean(room))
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
  }

  const setRoomEnabled = async (room: LiveRoom, isEnabled: boolean) => {
    setTogglingRoomId(room.id)
    try {
      await apiClient.put<LiveRoom>(`/live-rooms/${room.id}/enabled`, { isEnabled })
      toast.success(isEnabled ? '直播间已启用。' : '直播间已停用。')
      await loadRooms()
    } catch (error) {
      toast.error(getApiErrorMessage(error, '切换启用状态失败，请稍后重试。'))
    } finally {
      setTogglingRoomId('')
    }
  }

  const refreshRoom = async (room: LiveRoom) => {
    if (refreshingRoomId === room.id) return
    setRefreshingRoomId(room.id)
    try {
      await apiClient.post(`/live-rooms/${room.id}/refresh`)
      toast.success('状态已刷新。')
      await loadRooms()
    } catch (error) {
      toast.error(getApiErrorMessage(error, '刷新状态失败，请稍后重试。'))
    } finally {
      setRefreshingRoomId(null)
    }
  }

  const copyRoomLink = async (room: LiveRoom) => {
    const url = room.originalLiveRoomUrl || room.sourceUrl
    try {
      await navigator.clipboard.writeText(url)
      toast.success('直播间链接已复制。')
    } catch {
      toast.error('复制链接失败，请手动复制。')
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
      toast.success('直播间列表已导出。')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '导出直播间列表失败，请稍后重试。'))
    } finally {
      setExportLoading(false)
    }
  }

  const batchSetRoomsEnabled = async (isEnabled: boolean) => {
    if (selectedIds.length === 0) {
      toast.warning('请先选择直播间。')
      return
    }
    setBatchLoading(true)
    try {
      const { data } = await apiClient.post<BatchLiveRoomsResult>('/live-rooms/batch/enabled', {
        liveRoomIds: selectedIds,
        isEnabled
      })
      toast.success(
        `${isEnabled ? '启用' : '停用'}完成：成功 ${data.successCount} 个，失败 ${data.failedCount} 个。`
      )
      setSelectedIds([])
      await loadRooms()
    } catch (error) {
      toast.error(getApiErrorMessage(error, '批量操作失败，请稍后重试。'))
    } finally {
      setBatchLoading(false)
    }
  }

  const openBatchDelete = () => {
    if (selectedRooms.length === 0) {
      toast.warning('请先选择直播间。')
      return
    }
    setDeleteTarget({ room: null, ids: selectedRooms.map((room) => room.id) })
  }

  const confirmDelete = async () => {
    if (!deleteTarget) return
    setDeleting(true)
    try {
      if (deleteTarget.room) {
        await apiClient.delete(`/live-rooms/${deleteTarget.room.id}`)
        toast.success('直播间已删除。')
      } else {
        const { data } = await apiClient.post<BatchLiveRoomsResult>('/live-rooms/batch/delete', {
          liveRoomIds: deleteTarget.ids
        })
        toast.success(`删除完成：成功 ${data.successCount} 个，失败 ${data.failedCount} 个。`)
      }
      setDeleteTarget(null)
      setSelectedIds([])
      await loadRooms()
    } catch (error) {
      toast.error(getApiErrorMessage(error, '删除直播间失败，请稍后重试。'))
    } finally {
      setDeleting(false)
    }
  }

  const openRecordDialog = (room: LiveRoom) => {
    if (!room.isEnabled) {
      toast.warning('该直播间当前已停用，请先启用。')
      return
    }
    setRecordRoom(room)
  }

  const openDetail = (room: LiveRoom) => {
    setDetailRoom(room)
    setDetailOpen(true)
  }

  const renderActionsMenu = (room: LiveRoom) => (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant='outline' size='sm' className='px-2' aria-label='更多操作'>
          <MoreHorizontal />
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align='end'>
        <DropdownMenuItem disabled={!room.isEnabled} onClick={() => openRecordDialog(room)}>
          开始录制
        </DropdownMenuItem>
        <DropdownMenuItem onClick={() => void refreshRoom(room)}>刷新状态</DropdownMenuItem>
        <DropdownMenuItem onClick={() => setSettingsRoom(room)}>房间配置</DropdownMenuItem>
        <DropdownMenuItem onClick={() => void copyRoomLink(room)}>复制链接</DropdownMenuItem>
        <DropdownMenuItem onClick={() => openOriginalRoom(room)}>打开原房间</DropdownMenuItem>
        <DropdownMenuSeparator />
        <DropdownMenuItem
          variant='destructive'
          onClick={() => setDeleteTarget({ room, ids: [] })}
        >
          删除
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )

  const pageTitle = '直播间'

  return (
    <Main className='space-y-6'>
      <PageHeader
        title={pageTitle}
        actions={
          <>
            <Button variant='outline' onClick={() => void loadRooms()} disabled={loading}>
              <RefreshCw className={loading ? 'animate-spin' : undefined} />
              刷新
            </Button>
            <Button variant='outline' onClick={() => setImportOpen(true)}>
              <Upload />
              批量导入
            </Button>
            <Button variant='outline' disabled={exportLoading} onClick={() => void exportRooms()}>
              {exportLoading ? <Loader2 className='animate-spin' /> : <Download />}
              导出
            </Button>
            <Button onClick={() => setCreateOpen(true)}>
              <Plus />
              新增直播间
            </Button>
          </>
        }
      />

      {loadError && (
        <Alert variant='destructive'>
          <AlertTitle>{loadError}</AlertTitle>
        </Alert>
      )}

      {recentTrackedJobs.length > 0 && (
        <div className='space-y-2'>
          {recentTrackedJobs.map((job) => (
            <OperationProgressCard key={job.id} job={job} dismissible />
          ))}
        </div>
      )}

      <Card className='gap-0 overflow-hidden py-0'>
        <div className='flex items-center justify-between gap-2 px-5 pt-4'>
          <h2 className='text-sm font-semibold tracking-tight'>直播间列表</h2>
          <span className='text-xs text-muted-foreground tabular-nums'>共 {rooms.length} 个</span>
        </div>
        <div className='flex flex-col gap-3 border-b px-5 pt-4 pb-4 lg:flex-row lg:items-center'>
          <div className='flex flex-1 flex-wrap items-center gap-2'>
            <div className='relative w-full sm:w-72'>
              <Search className='pointer-events-none absolute top-1/2 inset-s-2.5 size-4 -translate-y-1/2 text-muted-foreground' />
              <Input
                value={roomSearch}
                onChange={(event) => setRoomSearch(event.target.value)}
                placeholder='搜索直播间、主播或 Room ID'
                className='ps-8'
              />
            </div>
            <Select value={roomState} onValueChange={setRoomState}>
              <SelectTrigger className='w-[128px]' aria-label='直播间状态筛选'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='all'>全部状态</SelectItem>
                <SelectItem value='live'>正在直播</SelectItem>
                <SelectItem value='recording'>正在录制</SelectItem>
                <SelectItem value='enabled'>已启用</SelectItem>
                <SelectItem value='disabled'>已停用</SelectItem>
              </SelectContent>
            </Select>
          </div>

          <div className='flex flex-wrap items-center gap-x-4 gap-y-2'>
            <MetricChips
              items={[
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
                  启用
                </Button>
                <Button
                  size='sm'
                  variant='ghost'
                  className='h-7 px-2'
                  disabled={batchLoading}
                  onClick={() => void batchSetRoomsEnabled(false)}
                >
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
              actionText={rooms.length === 0 ? undefined : '清除筛选'}
              onAction={() => clearFilters()}
            />
          </div>
        ) : isMobile ? (
          <div className='space-y-3 p-4'>
            {paginatedMobileRooms.map((room) => (
              <article key={room.id} className='room-card rounded-xl border bg-card p-4'>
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
                    disabled={togglingRoomId === room.id}
                    onCheckedChange={(checked) => void setRoomEnabled(room, checked)}
                    aria-label='录制开关'
                  />
                </div>

                <div className='mt-3 flex flex-wrap items-center gap-1.5'>
                  <RoomBadges room={room} />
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
                  <Button size='sm' className='flex-1' onClick={() => openDetail(room)}>
                    查看详情
                  </Button>
                  {renderActionsMenu(room)}
                </div>
              </article>
            ))}

            {mobilePageCount > 1 && (
              <div className='mobile-room-pagination flex items-center justify-between pt-1'>
                <Button
                  size='sm'
                  variant='outline'
                  disabled={safeMobilePage <= 1}
                  onClick={() => setMobilePage((page) => Math.max(1, page - 1))}
                >
                  <ChevronLeft />
                  上一页
                </Button>
                <span className='text-xs text-muted-foreground tabular-nums'>
                  {safeMobilePage} / {mobilePageCount}
                </span>
                <Button
                  size='sm'
                  variant='outline'
                  disabled={safeMobilePage >= mobilePageCount}
                  onClick={() => setMobilePage((page) => Math.min(mobilePageCount, page + 1))}
                >
                  下一页
                  <ChevronRight />
                </Button>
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
                      checked={allFilteredSelected}
                      onCheckedChange={toggleSelectAll}
                    />
                  </TableHead>
                  <TableHead className='w-[27%]'>直播间</TableHead>
                  <TableHead className='w-[13%]'>状态</TableHead>
                  <TableHead className='w-[26%]'>最近事件</TableHead>
                  <TableHead className='w-[140px]'>最近巡检</TableHead>
                  <TableHead className='w-[70px]'>启用</TableHead>
                  <TableHead className='w-[116px] pe-4 text-right'>操作</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {filteredRooms.map((room) => (
                  <TableRow key={room.id} className='group'>
                    <TableCell className='ps-4'>
                      <Checkbox
                        aria-label={`选择 ${roomTitle(room)}`}
                        checked={selectedIds.includes(room.id)}
                        onCheckedChange={() => toggleSelect(room.id)}
                      />
                    </TableCell>
                    <TableCell>
                      <div className='flex items-center gap-3'>
                        <RoomAvatar room={room} size={40} />
                        <div className='min-w-0'>
                          <div className='flex items-center gap-1.5'>
                            <span className='truncate text-sm font-medium'>{roomTitle(room)}</span>
                            {room.isPinned && (
                              <StatusBadge label='置顶' status='completed' size='sm' />
                            )}
                            {room.isPriority && (
                              <StatusBadge label='重点' status='retrying' size='sm' />
                            )}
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
                    <TableCell>
                      <div className='flex flex-col items-start gap-1'>
                        <StatusBadge
                          size='sm'
                          label={roomAvailabilityLabel(room)}
                          status={room.availabilityStatus}
                          context='availability'
                        />
                        <StatusBadge
                          size='sm'
                          label={currentRecordingStateLabelMap[room.currentRecordingState]}
                          status={room.currentRecordingState}
                          context='recording'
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
                          <span>{formatDate(room.lastAutoStartDecisionAt)}</span>
                        </div>
                      </div>
                    </TableCell>
                    <TableCell className='text-xs text-muted-foreground'>
                      {formatDate(room.lastCheckedAt)}
                    </TableCell>
                    <TableCell>
                      <Switch
                        checked={room.isEnabled}
                        disabled={togglingRoomId === room.id}
                        onCheckedChange={(checked) => void setRoomEnabled(room, checked)}
                        aria-label={`切换 ${roomTitle(room)} 录制开关`}
                      />
                    </TableCell>
                    <TableCell className='pe-4'>
                      <div className='flex items-center justify-end gap-1'>
                        <Button size='sm' variant='outline' onClick={() => openDetail(room)}>
                          查看
                        </Button>
                        {renderActionsMenu(room)}
                      </div>
                    </TableCell>
                  </TableRow>
                ))}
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
              <RoomBadges room={detailRoom} />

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
                <h3 className='text-xs font-medium text-muted-foreground'>房间配置</h3>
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
              onClick={() => {
                if (detailRoom) setSettingsRoom(detailRoom)
              }}
            >
              配置
            </Button>
            <Button
              disabled={!detailRoom?.isEnabled}
              onClick={() => {
                if (detailRoom) openRecordDialog(detailRoom)
              }}
            >
              开始录制
            </Button>
          </SheetFooter>
        </SheetContent>
      </Sheet>

      <CreateRoomDialog open={createOpen} onOpenChange={setCreateOpen} onCreated={loadRooms} />
      <ImportRoomsDialog open={importOpen} onOpenChange={setImportOpen} onTracked={loadRooms} />
      <StartRecordingDialog
        open={Boolean(recordRoom)}
        onOpenChange={(open) => !open && setRecordRoom(null)}
        room={recordRoom}
      />
      <RoomSettingsDialog
        open={Boolean(settingsRoom)}
        onOpenChange={(open) => !open && setSettingsRoom(null)}
        room={settingsRoom}
        onSaved={(updated) => {
          setRooms((prev) => prev.map((item) => (item.id === updated.id ? updated : item)))
          if (detailRoom?.id === updated.id) setDetailRoom(updated)
        }}
      />

      <ConfirmDialog
        open={Boolean(deleteTarget)}
        onOpenChange={(open) => !open && !deleting && setDeleteTarget(null)}
        title={deleteTarget?.room ? '删除直播间' : '批量删除直播间'}
        desc={
          deleteTarget?.room
            ? `确认删除直播间 ${deleteTarget.room.roomId} 吗？关联记录会一并清理。`
            : `确认删除选中的 ${deleteTarget?.ids.length ?? 0} 个直播间吗？关联记录会一并清理。`
        }
        confirmText='确认删除'
        cancelBtnText='取消'
        destructive
        isLoading={deleting}
        handleConfirm={() => void confirmDelete()}
        className='sm:max-w-md'
      />
    </Main>
  )
}
