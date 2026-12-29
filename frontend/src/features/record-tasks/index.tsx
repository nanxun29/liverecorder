import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import {
  ChevronDown,
  FileX,
  Filter,
  FolderX,
  Info,
  Loader2,
  MoreHorizontal,
  RefreshCw,
  StopCircle,
  Trash2,
  Upload,
  X,
  Zap
} from 'lucide-react'
import apiClient, {
  buildApiUrl,
  getApiErrorMessage,
  getBackendUnavailableMessage
} from '@/api/client'
import { getOperationJobTitle, isTerminalStatus, type OperationJob } from '@/api/operations'
import { markBackendAvailable, markBackendUnavailable } from '@/lib/backend-status'
import { formatDate, formatDurationSeconds as formatDuration, formatFileSize } from '@/lib/format'
import { useOperationsStore } from '@/stores/operations-store'
import { useIsMobile } from '@/hooks/use-mobile'
import type {
  CleanupOperation,
  CleanupVideoFileCondition,
  DeleteConditionalSessionsRequest,
  RecordSession,
  RecordSessionListResponse,
  RecordTask
} from '@/types'
import {
  formatQualityLabel,
  outputFormatLabelMap,
  saveModeLabelMap,
  sessionStatusLabelMap,
  taskStatusLabelMap,
  uploadStatusLabelMap
} from '@/types'
import { Main } from '@/components/layout/main'
import { MetricChips, PageHeader } from '@/components/page-header'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { EmptyState } from '@/components/empty-state'
import { HeaderStatusPill, HintTooltip, LoadErrorAlert } from '@/components/page-error-alert'
import { SearchInput } from '@/components/search-input'
import { StatusBadge } from '@/components/status-badge'
import { OperationProgressCard } from '@/components/operation/operation-progress-card'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle
} from '@/components/ui/dialog'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger
} from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import { PaginationBar } from '@/components/pagination-bar'
import { Skeleton } from '@/components/ui/skeleton'
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetFooter,
  SheetHeader,
  SheetTitle
} from '@/components/ui/sheet'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow
} from '@/components/ui/table'

const CLEANUP_STORAGE_KEY = 'live-recorder-record-tasks-cleanup-operation-id'

type DeleteMode =
  | 'tasks'
  | 'sessions'
  | 'conditional-sessions'
  | 'mixed'
  | 'empty-sessions'
  | 'missing-file-tasks'

const cleanupStatusLabelMap: Record<CleanupOperation['status'], string> = {
  queued: '排队中',
  running: '执行中',
  completed: '已完成',
  failed: '已失败',
  cancelled: '已取消'
}

const conditionalVideoFileOptions: { label: string; value: CleanupVideoFileCondition }[] = [
  { label: '不限文件状态', value: 'any' },
  { label: '全部视频文件不存在', value: 'allMissing' },
  { label: '全部视频文件存在', value: 'allPresent' }
]

const conditionalTaskStatusOptions = Object.entries(taskStatusLabelMap)
  .map(([value, label]) => ({ value: Number(value), label }))
  .filter((o) => o.value !== 1 && o.value !== 2 && o.value !== 3)

function isActiveStatus(status: number) {
  return status === 1 || status === 2 || status === 3 || status === 7
}

function isDeletableTask(task: RecordTask) {
  return !isActiveStatus(task.status)
}

function canTriggerSegmentCompleted(task: RecordTask) {
  return !isActiveStatus(task.status) && Boolean(task.outputFilePath)
}

function hasPostProcess(task: RecordTask) {
  return Boolean(task.postProcessStage)
}

function formatProgress(value?: number) {
  return typeof value === 'number' && Number.isFinite(value) ? `${value.toFixed(0)}%` : '处理中'
}

function TaskProgress({ task }: { task: RecordTask }) {
  if (!hasPostProcess(task)) return null
  const percent = Math.max(0, Math.min(100, task.postProcessProgressPercent ?? 0))
  return (
    <div className='min-w-[150px] space-y-1'>
      <div className='text-xs text-muted-foreground'>{task.postProcessStage}</div>
      <div className='h-1.5 w-full overflow-hidden rounded-full bg-muted'>
        <div className='h-full rounded-full bg-primary' style={{ width: `${percent}%` }} />
      </div>
      <div className='text-xs text-muted-foreground'>
        {task.postProcessDetail || formatProgress(task.postProcessProgressPercent)}
      </div>
    </div>
  )
}

export function RecordTasksPage() {
  const navigate = useNavigate()
  const isMobile = useIsMobile()
  const operationsJobs = useOperationsStore((state) => state.jobs)
  const trackedIds = useOperationsStore((state) => state.trackedIds)

  const pageSize = isMobile ? 8 : 12

  const [sessions, setSessions] = useState<RecordSession[]>([])
  const [loading, setLoading] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [realtimeError, setRealtimeError] = useState('')
  const [, setRealtimeConnected] = useState(false)
  const [sessionSearch, setSessionSearch] = useState('')
  const [sessionState, setSessionState] = useState('all')
  const [currentPage, setCurrentPage] = useState(1)
  const [totalCount, setTotalCount] = useState(0)
  const [totalSessionCount, setTotalSessionCount] = useState(0)
  const [activeSessionCount, setActiveSessionCount] = useState(0)
  const [totalTaskCount, setTotalTaskCount] = useState(0)
  const [totalDanmakuCount, setTotalDanmakuCount] = useState(0)
  const [, setActivePanels] = useState<string[]>([])
  const [selectedSessionIds, setSelectedSessionIds] = useState<string[]>([])
  const [selectedTaskMap, setSelectedTaskMap] = useState<Record<string, RecordTask>>({})
  const [stoppingSessionId, setStoppingSessionId] = useState<string | null>(null)
  const [uploadingSessionId, setUploadingSessionId] = useState<string | null>(null)
  const [uploadingTaskId, setUploadingTaskId] = useState<string | null>(null)
  const [triggeringTaskId, setTriggeringTaskId] = useState<string | null>(null)
  const [deleting, setDeleting] = useState(false)
  const [cleanupOperation, setCleanupOperation] = useState<CleanupOperation | null>(null)
  const [sheetSession, setSheetSession] = useState<RecordSession | null>(null)
  const [stopConfirmSession, setStopConfirmSession] = useState<RecordSession | null>(null)

  const [deleteDialog, setDeleteDialog] = useState<{
    open: boolean
    mode: DeleteMode
    taskIds: string[]
    sessionIds: string[]
  }>({ open: false, mode: 'tasks', taskIds: [], sessionIds: [] })
  const [conditionalOpen, setConditionalOpen] = useState(false)
  const [conditionalFilter, setConditionalFilter] = useState<{
    videoFileCondition: CleanupVideoFileCondition
    taskStatuses: number[]
  }>({ videoFileCondition: 'allMissing', taskStatuses: [] })

  const activeRequestRef = useRef<AbortController | null>(null)
  const requestSerialRef = useRef(0)
  const cleanupTimerRef = useRef<number | null>(null)
  const searchTimerRef = useRef<number | null>(null)
  const eventSourceRef = useRef<EventSource | null>(null)
  const stateRef = useRef({ sessionSearch, sessionState, currentPage, pageSize })
  stateRef.current = { sessionSearch, sessionState, currentPage, pageSize }
  const mountedRef = useRef(true)

  useEffect(() => {
    mountedRef.current = true
    return () => {
      mountedRef.current = false
    }
  }, [])

  const cleanupFinished =
    cleanupOperation?.status === 'completed' ||
    cleanupOperation?.status === 'failed' ||
    cleanupOperation?.status === 'cancelled'

  const applySessionsSnapshot = useCallback(
    (
      data: RecordSession[],
      options?: { resetPanels?: boolean; resetSelection?: boolean }
    ) => {
      setSessions(data)
      const nextSessionIds = new Set(data.map((item) => item.id))
      const nextTaskMap = new Map<string, RecordTask>()
      data.forEach((session) => session.tasks.forEach((task) => nextTaskMap.set(task.id, task)))

      if (options?.resetPanels) {
        setActivePanels(data.slice(0, 4).map((item) => item.id))
      } else {
        setActivePanels((prev) => {
          const kept = prev.filter((id) => nextSessionIds.has(id))
          return kept.length > 0 ? kept : data.slice(0, 4).map((item) => item.id)
        })
      }

      if (options?.resetSelection) {
        setSelectedSessionIds([])
        setSelectedTaskMap({})
        return
      }

      setSelectedSessionIds((prev) => prev.filter((id) => nextSessionIds.has(id)))
      setSelectedTaskMap((prev) =>
        Object.fromEntries(
          Object.keys(prev)
            .map((taskId) => {
              const task = nextTaskMap.get(taskId)
              return task && isDeletableTask(task) ? [taskId, task] : null
            })
            .filter((item): item is [string, RecordTask] => Boolean(item))
        )
      )
    },
    []
  )

  const loadSessions = useCallback(
    async (
      options: {
        resetPanels?: boolean
        resetSelection?: boolean
        background?: boolean
        preserveScroll?: boolean
        cancelPrevious?: boolean
        page?: number
      } = {}
    ) => {
      if (activeRequestRef.current && !options.cancelPrevious) {
        return
      }

      activeRequestRef.current?.abort()
      const controller = new AbortController()
      activeRequestRef.current = controller
      const serial = ++requestSerialRef.current
      const background = options.background === true
      const scrollY = window.scrollY
      const { sessionSearch: searchValue, sessionState: stateValue } = stateRef.current
      const page = options.page ?? stateRef.current.currentPage
      const take = stateRef.current.pageSize

      if (!background) {
        setLoading(true)
        setLoadError('')
      }

      try {
        const params: Record<string, string | number> = {
          skip: (page - 1) * take,
          take,
          state: stateValue
        }
        const search = searchValue.trim()
        if (search) params.search = search

        const { data } = await apiClient.get<RecordSessionListResponse>('/record-sessions/page', {
          params,
          signal: controller.signal
        })
        if (serial !== requestSerialRef.current || !mountedRef.current) return

        const maxPage = Math.max(1, Math.ceil(data.totalCount / take))
        if (page > maxPage) {
          setCurrentPage(maxPage)
          queueMicrotask(() => void loadSessions({ ...options, page: maxPage, cancelPrevious: true }))
          return
        }

        applySessionsSnapshot(data.items, {
          resetPanels: options.resetPanels ?? true,
          resetSelection: options.resetSelection ?? true
        })
        setTotalCount(data.totalCount)
        setTotalSessionCount(data.totalSessionCount)
        setActiveSessionCount(data.activeSessionCount)
        setTotalTaskCount(data.totalTaskCount)
        setTotalDanmakuCount(data.totalDanmakuCount)
        markBackendAvailable()
        if (options.preserveScroll) {
          requestAnimationFrame(() => window.scrollTo({ top: scrollY }))
        }
      } catch (error) {
        if (controller.signal.aborted) return
        setLoadError(getApiErrorMessage(error, '录制会话加载失败，请稍后重试。'))
      } finally {
        if (serial === requestSerialRef.current) {
          activeRequestRef.current = null
          if (mountedRef.current) setLoading(false)
        }
      }
    },
    [applySessionsSnapshot]
  )

  // Initial load + reload when search/state/pageSize changes
  useEffect(() => {
    void loadSessions({ cancelPrevious: true })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sessionState, pageSize])

  const lastSearchRef = useRef(sessionSearch)

  useEffect(() => {
    if (lastSearchRef.current === sessionSearch) return
    lastSearchRef.current = sessionSearch
    if (searchTimerRef.current !== null) window.clearTimeout(searchTimerRef.current)
    searchTimerRef.current = window.setTimeout(() => {
      setCurrentPage(1)
      void loadSessions({ cancelPrevious: true, resetPanels: true, resetSelection: true, page: 1 })
    }, 300)
    return () => {
      if (searchTimerRef.current !== null) window.clearTimeout(searchTimerRef.current)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sessionSearch])

  const closeRealtimeUpdates = useCallback(() => {
    eventSourceRef.current?.close()
    eventSourceRef.current = null
  }, [])

  const connectRealtimeUpdates = useCallback(() => {
    if (typeof window === 'undefined' || typeof EventSource === 'undefined') {
      setRealtimeError('当前浏览器不支持实时更新，仍可手动刷新列表。')
      return
    }
    if (document.visibilityState !== 'visible') return
    const token = localStorage.getItem('live-recorder-token')
    if (!token) {
      setRealtimeError('未检测到登录凭证，实时更新未启用。')
      return
    }

    closeRealtimeUpdates()
    const source = new EventSource(buildApiUrl('/record-sessions/stream', { access_token: token }))
    eventSourceRef.current = source
    source.onopen = () => {
      setRealtimeConnected(true)
      setRealtimeError('')
      setLoadError('')
      markBackendAvailable()
    }
    source.addEventListener('refresh', () => {
      void loadSessions({
        background: true,
        preserveScroll: true,
        resetPanels: false,
        resetSelection: false
      })
    })
    source.onerror = () => {
      setRealtimeConnected(false)
      setRealtimeError('实时更新连接中断，正在自动重连。')
      markBackendUnavailable(getBackendUnavailableMessage())
    }
  }, [closeRealtimeUpdates, loadSessions])

  // cleanup operation tracking
  const stopCleanupPolling = useCallback(() => {
    if (cleanupTimerRef.current !== null) window.clearTimeout(cleanupTimerRef.current)
    cleanupTimerRef.current = null
  }, [])

  const refreshCleanupOperation = useCallback(
    async (operationId: string, options?: { silent?: boolean }) => {
      try {
        const { data } = await apiClient.get<CleanupOperation>(`/cleanup-operations/${operationId}`)
        if (!mountedRef.current) return
        setCleanupOperation(data)
        sessionStorage.setItem(CLEANUP_STORAGE_KEY, data.id)
        if (data.status === 'queued' || data.status === 'running') {
          stopCleanupPolling()
          cleanupTimerRef.current = window.setTimeout(() => {
            void refreshCleanupOperation(operationId, { silent: true })
          }, 2000)
          return
        }
        stopCleanupPolling()
        await loadSessions({ resetPanels: false, resetSelection: false })
      } catch (error) {
        stopCleanupPolling()
        if (!options?.silent) {
          toast.error(getApiErrorMessage(error, '清理任务状态加载失败，请稍后重试'))
        }
      }
    },
    [loadSessions, stopCleanupPolling]
  )

  const startCleanupTracking = useCallback(
    (operation: CleanupOperation) => {
      setCleanupOperation(operation)
      sessionStorage.setItem(CLEANUP_STORAGE_KEY, operation.id)
      stopCleanupPolling()
      if (operation.status === 'queued' || operation.status === 'running') {
        cleanupTimerRef.current = window.setTimeout(() => {
          void refreshCleanupOperation(operation.id, { silent: true })
        }, 2000)
      }
    },
    [refreshCleanupOperation, stopCleanupPolling]
  )

  useEffect(() => {
    const storedId = sessionStorage.getItem(CLEANUP_STORAGE_KEY)
    if (storedId) {
      void refreshCleanupOperation(storedId, { silent: true })
    }
    void useOperationsStore.getState().resumeTracked()
    connectRealtimeUpdates()

    const handleVisibility = () => {
      if (document.visibilityState === 'visible') {
        void loadSessions({
          background: true,
          preserveScroll: true,
          resetPanels: false,
          resetSelection: false
        }).finally(() => connectRealtimeUpdates())
        return
      }
      closeRealtimeUpdates()
    }
    document.addEventListener('visibilitychange', handleVisibility)
    return () => {
      document.removeEventListener('visibilitychange', handleVisibility)
      closeRealtimeUpdates()
      stopCleanupPolling()
      activeRequestRef.current?.abort()
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // 运行中的任务由顶部全局进度条统一展示，这里只保留已结束的任务供用户收起。
  const recentTrackedJobs = useMemo(
    () =>
      trackedIds
        .map((id) => operationsJobs[id])
        .filter((job) => Boolean(job) && isTerminalStatus(job.status))
        .sort((a, b) => (b.createdAt ?? '').localeCompare(a.createdAt ?? ''))
        .slice(0, 5),
    [operationsJobs, trackedIds]
  )

  const selectedTasks = Object.values(selectedTaskMap)
  const mixedSelectionLabel =
    selectedSessionIds.length > 0 || selectedTasks.length > 0
      ? `（${[
          selectedSessionIds.length > 0 ? `会话${selectedSessionIds.length}` : '',
          selectedTasks.length > 0 ? `分片${selectedTasks.length}` : ''
        ]
          .filter(Boolean)
          .join('/')}）`
      : ''

  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize))
  const safePage = Math.min(currentPage, totalPages)

  const handlePageChange = (page: number) => {
    setCurrentPage(page)
    void loadSessions({ cancelPrevious: true, resetPanels: true, resetSelection: true, page }).then(
      () => window.scrollTo({ top: 0, behavior: 'smooth' })
    )
  }

  const openDetail = (task: RecordTask) => {
    void navigate({ to: '/record-tasks/$id', params: { id: task.id } })
  }
  const openSessionDetail = (session: RecordSession) => {
    void navigate({ to: '/record-sessions/$id', params: { id: session.id } })
  }

  const stopSession = async (session: RecordSession) => {
    setStoppingSessionId(session.id)
    try {
      await apiClient.post(`/record-sessions/${session.id}/stop`)
      toast.success('已发送停止会话请求')
      await loadSessions({ resetPanels: false, resetSelection: false })
    } catch (error) {
      toast.error(getApiErrorMessage(error, '停止会话失败，请稍后重试'))
    } finally {
      setStoppingSessionId(null)
    }
  }

  const uploadSession = async (session: RecordSession) => {
    setUploadingSessionId(session.id)
    try {
      const { data } = await apiClient.post<OperationJob>(`/record-sessions/${session.id}/upload`)
      useOperationsStore.getState().track(data, () => {
        void loadSessions({ resetPanels: false, resetSelection: false })
      })
      toast.success('会话上传已提交后台，可在顶部进度栏查看或取消')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '会话上传失败，请稍后重试'))
    } finally {
      setUploadingSessionId(null)
    }
  }

  const uploadTask = async (task: RecordTask) => {
    setUploadingTaskId(task.id)
    try {
      const { data } = await apiClient.post<OperationJob>(`/record-tasks/${task.id}/upload`)
      useOperationsStore.getState().track(data, () => {
        void loadSessions({ resetPanels: false, resetSelection: false })
      })
      toast.success('分片上传已提交后台')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '分片上传失败，请稍后重试'))
    } finally {
      setUploadingTaskId(null)
    }
  }

  const triggerSegmentCompleted = async (task: RecordTask) => {
    setTriggeringTaskId(task.id)
    try {
      const { data } = await apiClient.post<OperationJob>(
        `/record-tasks/${task.id}/trigger-segment-completed`
      )
      useOperationsStore.getState().track(data)
      toast.success('已提交后台执行分片完成事件脚本')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '手动触发分片完成事件失败，请稍后重试'))
    } finally {
      setTriggeringTaskId(null)
    }
  }

  const cancelCleanupOperation = async (id: string) => {
    try {
      const { data } = await apiClient.post<CleanupOperation>(`/cleanup-operations/${id}/cancel`)
      setCleanupOperation(data)
      toast.info('已发送取消请求，清理任务会在当前批次结束时停止')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '取消失败，请稍后重试'))
    }
  }

  const clearTrackedCleanupOperation = () => {
    setCleanupOperation(null)
    sessionStorage.removeItem(CLEANUP_STORAGE_KEY)
    stopCleanupPolling()
  }

  // selection
  const isSessionSelected = (sessionId: string) => selectedSessionIds.includes(sessionId)
  const setSessionSelected = (sessionId: string, selected: boolean) => {
    setSelectedSessionIds((prev) =>
      selected
        ? prev.includes(sessionId)
          ? prev
          : [...prev, sessionId]
        : prev.filter((id) => id !== sessionId)
    )
  }

  const setTaskSelected = (_session: RecordSession, task: RecordTask, selected: boolean) => {
    setSelectedTaskMap((prev) => {
      const next = { ...prev }
      if (selected && isDeletableTask(task)) {
        next[task.id] = task
      } else {
        delete next[task.id]
      }
      return next
    })
  }

  const deleteDialogSessionsCount = deleteDialog.sessionIds.length
  const deleteDialogTasksCount = deleteDialog.taskIds.length

  const conditionalSummary = useMemo(() => {
    const parts = [
      conditionalFilter.videoFileCondition === 'allMissing'
        ? '全部视频文件不存在'
        : conditionalFilter.videoFileCondition === 'allPresent'
          ? '全部视频文件存在'
          : '不限文件状态'
    ]
    if (conditionalFilter.taskStatuses.length > 0) {
      parts.push(`全部分片状态属于 ${conditionalFilter.taskStatuses.length} 个已选状态`)
    }
    return parts.join('，')
  }, [conditionalFilter])

  const deleteTitle: Record<DeleteMode, string> = {
    tasks: '删除分片任务',
    sessions: '删除录制会话',
    'conditional-sessions': '清理命中条件的会话',
    mixed: '删除已选会话和分片',
    'empty-sessions': '清理无分片会话',
    'missing-file-tasks': '清理无文件分片'
  }
  const deleteLead = (() => {
    switch (deleteDialog.mode) {
      case 'mixed':
        return `删除 ${deleteDialogSessionsCount} 个会话和 ${deleteDialogTasksCount} 个分片任务，会话由后台清理任务继续处理。`
      case 'sessions':
        return `删除 ${deleteDialogSessionsCount} 个录制会话（先停止录制再清理记录）。`
      case 'conditional-sessions':
        return `按“${conditionalSummary}”筛选并清理命中的会话。`
      case 'empty-sessions':
        return '清理所有没有分片任务的会话。'
      case 'missing-file-tasks':
        return '清理视频文件已丢失的分片任务，空会话会一并移除。'
      default:
        return `删除 ${deleteDialogTasksCount} 个分片任务。`
    }
  })()

  const openDeleteDialog = (mode: DeleteMode, taskIds: string[] = [], sessionIds: string[] = []) => {
    setDeleteDialog({ open: true, mode, taskIds: [...taskIds], sessionIds: [...sessionIds] })
  }

  const openMixedDelete = () => {
    if (selectedSessionIds.length === 0 && selectedTasks.length === 0) {
      toast.warning('请先选择要删除的会话或分片')
      return
    }
    openDeleteDialog(
      'mixed',
      selectedTasks.map((item) => item.id),
      selectedSessionIds
    )
  }

  const confirmDelete = async (deleteFiles: boolean) => {
    const mode = deleteDialog.mode
    const deletingSessions = mode === 'sessions'
    const deletingConditional = mode === 'conditional-sessions'
    const deletingEmpty = mode === 'empty-sessions'
    const deletingMissing = mode === 'missing-file-tasks'
    const deletingMixed = mode === 'mixed'
    const hasSelection = deletingMixed
      ? deleteDialog.sessionIds.length > 0 || deleteDialog.taskIds.length > 0
      : deletingSessions
        ? deleteDialog.sessionIds.length > 0
        : deleteDialog.taskIds.length > 0

    if (!deletingConditional && !deletingEmpty && !deletingMissing && !hasSelection) {
      setDeleteDialog((prev) => ({ ...prev, open: false }))
      return
    }

    setDeleting(true)
    try {
      let createdCleanup: CleanupOperation | null = null
      let createdTaskJob: OperationJob | null = null

      if (mode === 'tasks') {
        const { data } = await apiClient.post<OperationJob>('/record-tasks/delete', {
          taskIds: deleteDialog.taskIds,
          deleteFiles
        })
        createdTaskJob = data
      } else if (deletingSessions) {
        const { data } = await apiClient.post<CleanupOperation>('/record-sessions/delete', {
          sessionIds: deleteDialog.sessionIds,
          deleteFiles
        })
        createdCleanup = data
      } else if (deletingConditional) {
        const request: DeleteConditionalSessionsRequest = {
          videoFileCondition: conditionalFilter.videoFileCondition,
          taskStatuses: [...conditionalFilter.taskStatuses],
          deleteFiles
        }
        const { data } = await apiClient.post<CleanupOperation>(
          '/record-sessions/delete-conditional',
          request
        )
        createdCleanup = data
      } else if (deletingEmpty) {
        const { data } = await apiClient.post<CleanupOperation>('/record-sessions/delete-empty', {
          deleteFiles
        })
        createdCleanup = data
      } else if (deletingMissing) {
        const { data } = await apiClient.post<OperationJob>('/record-tasks/delete-missing-files', {
          deleteFiles
        })
        createdTaskJob = data
      } else if (deletingMixed) {
        if (deleteDialog.taskIds.length > 0) {
          const { data } = await apiClient.post<OperationJob>('/record-tasks/delete', {
            taskIds: deleteDialog.taskIds,
            deleteFiles
          })
          createdTaskJob = data
        }
        if (deleteDialog.sessionIds.length > 0) {
          const { data } = await apiClient.post<CleanupOperation>('/record-sessions/delete', {
            sessionIds: deleteDialog.sessionIds,
            deleteFiles
          })
          createdCleanup = data
        }
      }

      if (createdTaskJob) {
        useOperationsStore.getState().track(createdTaskJob, (job) => {
          const result = job.result as { deletedTaskCount?: number } | undefined
          if (job.status === 'succeeded') {
            toast.success(`后台删除完成：已删除分片 ${result?.deletedTaskCount ?? 0} 个`)
          }
          setSelectedTaskMap({})
          void loadSessions({ resetPanels: false, resetSelection: false })
        })
      }

      if (createdCleanup) {
        startCleanupTracking(createdCleanup)
      }

      setDeleteDialog({ open: false, mode: 'tasks', taskIds: [], sessionIds: [] })

      if (mode === 'missing-file-tasks') {
        toast.success(
          createdTaskJob
            ? '已提交后台清理任务，可在顶部进度栏查看或取消'
            : '未发现可清理的无文件分片'
        )
        return
      }
      if (mode === 'tasks') {
        toast.success(
          createdTaskJob
            ? '已提交后台删除任务，可在顶部进度栏查看或取消'
            : '已删除分片任务'
        )
        return
      }
      if (mode === 'mixed') {
        const parts: string[] = []
        if (createdCleanup) parts.push('会话清理已提交后台')
        if (createdTaskJob) parts.push('分片删除已提交后台')
        toast.success(parts.length > 0 ? parts.join('，') : '已提交删除任务')
        await loadSessions({ resetPanels: false, resetSelection: false })
        return
      }
      toast.success('后台清理任务已创建，页面会自动轮询进度')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '删除操作提交失败，请稍后重试'))
    } finally {
      setDeleting(false)
    }
  }

  const renderTaskActionsMenu = (session: RecordSession, task: RecordTask) => {
    const canTrigger = canTriggerSegmentCompleted(task)
    const canDeleteOrUpload = isDeletableTask(task)
    const canStop = isActiveStatus(task.status) && session.activeSegmentIndex === task.segmentIndex
    if (!canTrigger && !canDeleteOrUpload && !canStop) {
      return null
    }

    return (
      <DropdownMenu>
        <Tooltip>
          <TooltipTrigger asChild>
            <DropdownMenuTrigger asChild>
              <Button size='icon-sm' variant='ghost' aria-label='更多操作'>
                <MoreHorizontal />
              </Button>
            </DropdownMenuTrigger>
          </TooltipTrigger>
          <TooltipContent>更多操作</TooltipContent>
        </Tooltip>
        <DropdownMenuContent align='end'>
          {canTrigger && (
            <DropdownMenuItem
              disabled={triggeringTaskId === task.id}
              onClick={() => void triggerSegmentCompleted(task)}
            >
              <Zap />
              触发完成事件
            </DropdownMenuItem>
          )}
          {canDeleteOrUpload && (
            <DropdownMenuItem disabled={uploadingTaskId === task.id} onClick={() => void uploadTask(task)}>
              <Upload />
              上传
            </DropdownMenuItem>
          )}
          {canStop && (
            <DropdownMenuItem
              disabled={stoppingSessionId === session.id}
              onClick={() => setStopConfirmSession(session)}
            >
              <StopCircle />
              停止会话
            </DropdownMenuItem>
          )}
          {canDeleteOrUpload && (
            <>
              <DropdownMenuSeparator />
              <DropdownMenuItem
                variant='destructive'
                disabled={deleting}
                onClick={() => openDeleteDialog('tasks', [task.id])}
              >
                <Trash2 />
                删除
              </DropdownMenuItem>
            </>
          )}
        </DropdownMenuContent>
      </DropdownMenu>
    )
  }

  const renderSessionActionsMenu = (session: RecordSession) => (
    <DropdownMenu>
      <Tooltip>
        <TooltipTrigger asChild>
          <DropdownMenuTrigger asChild>
            <Button variant='ghost' size='icon-sm' aria-label='更多操作'>
              <MoreHorizontal />
            </Button>
          </DropdownMenuTrigger>
        </TooltipTrigger>
        <TooltipContent>更多操作</TooltipContent>
      </Tooltip>
      <DropdownMenuContent align='end'>
        <DropdownMenuItem
          disabled={uploadingSessionId === session.id}
          onClick={() => void uploadSession(session)}
        >
          <Upload />
          上传会话
        </DropdownMenuItem>
        {isActiveStatus(session.status) && (
          <DropdownMenuItem
            disabled={stoppingSessionId === session.id}
            onClick={() => setStopConfirmSession(session)}
          >
            <StopCircle />
            停止会话
          </DropdownMenuItem>
        )}
        <DropdownMenuSeparator />
        <DropdownMenuItem
          variant='destructive'
          disabled={deleting}
          onClick={() => openDeleteDialog('sessions', [], [session.id])}
        >
          <Trash2 />
          删除会话
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )

  const renderTaskCards = (session: RecordSession) => (
    <div className='grid gap-3'>
      {session.tasks.map((task) => (
        <article key={task.id} className='rounded-xl border bg-card p-3.5 text-xs'>
          <div className='flex items-start justify-between gap-2'>
            <div className='flex items-start gap-3'>
              <Checkbox
                className='mt-0.5'
                aria-label={`选择分片 ${task.segmentIndex}`}
                disabled={!isDeletableTask(task)}
                checked={Boolean(selectedTaskMap[task.id])}
                onCheckedChange={(checked) => setTaskSelected(session, task, checked === true)}
              />
              <div>
                <strong className='font-mono text-sm'>分片 #{task.segmentIndex}</strong>
                <div className='mt-0.5 text-muted-foreground'>
                  {formatDate(task.startedAt || task.createdAt)}
                </div>
              </div>
            </div>
            <div className='flex flex-wrap justify-end gap-1'>
              <StatusBadge size='sm' label={taskStatusLabelMap[task.status]} status={task.status} context='task' />
              {task.uploadStatus !== undefined && task.uploadStatus !== null && (
                <StatusBadge
                  size='sm'
                  label={uploadStatusLabelMap[task.uploadStatus] ?? String(task.uploadStatus)}
                  status={task.uploadStatus}
                  context='upload'
                />
              )}
            </div>
          </div>

          {hasPostProcess(task) && (
            <div className='mt-3'>
              <TaskProgress task={task} />
            </div>
          )}

          <dl className='mt-3 grid grid-cols-2 gap-2.5 rounded-lg bg-muted/40 p-3'>
            <div>
              <dt className='text-muted-foreground'>画质</dt>
              <dd className='mt-0.5'>{formatQualityLabel(task.preferredQuality)}</dd>
            </div>
            <div>
              <dt className='text-muted-foreground'>时长</dt>
              <dd className='mt-0.5'>{formatDuration(task.durationSeconds)}</dd>
            </div>
            <div className='col-span-2'>
              <dt className='text-muted-foreground'>输出文件</dt>
              <dd className='mt-0.5 font-mono break-all'>{task.outputFilePath || '--'}</dd>
            </div>
          </dl>

          <div className='mt-3 flex items-center gap-2'>
            <Button size='sm' className='flex-1' onClick={() => openDetail(task)}>
              查看分片详情
            </Button>
            {renderTaskActionsMenu(session, task)}
          </div>
        </article>
      ))}
    </div>
  )

  const cleanupProgressPercent =
    cleanupOperation && cleanupOperation.totalSessionCount > 0
      ? Math.min(
          100,
          Math.round((cleanupOperation.processedSessionCount / cleanupOperation.totalSessionCount) * 100)
        )
      : 0

  const sheetSelectedSession = sheetSession
    ? (sessions.find((item) => item.id === sheetSession.id) ?? sheetSession)
    : null

  return (
    <Main className='space-y-4 sm:space-y-6'>
      <PageHeader
        title='录制任务'
        badge={
          realtimeError ? (
            <HeaderStatusPill
              label='实时推送已断开'
              title='实时状态推送已断开'
              description={realtimeError}
              tone='warning'
            />
          ) : undefined
        }
        actions={
          <>
            <Button
              variant='outline'
              className='size-8 px-0 sm:h-9 sm:w-auto sm:px-3'
              onClick={() => void loadSessions()}
              disabled={loading}
            >
              <RefreshCw className={loading ? 'size-4 animate-spin' : 'size-4'} />
              <span className='sr-only sm:not-sr-only'>刷新</span>
            </Button>
            <HintTooltip
              content={
                selectedSessionIds.length === 0 && selectedTasks.length === 0
                  ? '请先勾选要删除的会话或分片'
                  : undefined
              }
            >
              <Button
                variant='outline'
                className='h-8 px-2.5 text-destructive hover:text-destructive sm:h-9 sm:px-3'
                disabled={(selectedSessionIds.length === 0 && selectedTasks.length === 0) || deleting}
                onClick={openMixedDelete}
              >
                {deleting ? <Loader2 className='size-4 animate-spin' /> : <Trash2 className='size-4' />}
                删除已选{mixedSelectionLabel}
              </Button>
            </HintTooltip>
          </>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={() => void loadSessions({ resetPanels: false, resetSelection: false })}
          retrying={loading}
        />
      )}

      {cleanupOperation && (
        <div className='rounded-xl border bg-card px-4 py-3.5 shadow-xs'>
          <div className='flex flex-col gap-3 sm:flex-row sm:items-center'>
            <div className='min-w-0 flex-1 space-y-2'>
              <div className='flex flex-wrap items-center gap-2'>
                <Trash2 className='size-4 text-muted-foreground' />
                <span className='text-sm font-medium'>清理任务</span>
                <StatusBadge
                  size='sm'
                  label={cleanupStatusLabelMap[cleanupOperation.status]}
                  status={cleanupOperation.status}
                  context='cleanup'
                />
                <span className='text-xs text-muted-foreground tabular-nums'>
                  {cleanupOperation.totalSessionCount === 0
                    ? cleanupOperation.status === 'queued'
                      ? '等待分析候选会话'
                      : '0 / 0'
                    : `${cleanupOperation.processedSessionCount} / ${cleanupOperation.totalSessionCount}`}
                </span>
              </div>
              {cleanupOperation.totalSessionCount > 0 && (
                <div className='h-1.5 w-full max-w-md overflow-hidden rounded-full bg-muted'>
                  <div
                    className='h-full rounded-full bg-primary transition-all'
                    style={{ width: `${cleanupProgressPercent}%` }}
                  />
                </div>
              )}
              <div className='flex flex-wrap gap-x-3 gap-y-1 text-xs text-muted-foreground'>
                {[
                  ['会话', cleanupOperation.deletedSessionCount],
                  ['分片', cleanupOperation.deletedTaskCount],
                  ['结果', cleanupOperation.deletedResultCount],
                  ['日志', cleanupOperation.deletedLogCount],
                  ['视频', cleanupOperation.deletedFileCount],
                  ['弹幕', cleanupOperation.deletedDanmakuFileCount]
                ].map(([label, count]) => (
                  <span key={label}>
                    {label} <strong className='font-medium text-foreground tabular-nums'>{count}</strong>
                  </span>
                ))}
              </div>
              {cleanupOperation.errorMessage && (
                <div className='text-xs text-destructive'>{cleanupOperation.errorMessage}</div>
              )}
              {cleanupOperation.warnings.length > 0 && (
                <ul className='list-disc space-y-0.5 pl-4 text-xs text-muted-foreground'>
                  {cleanupOperation.warnings.slice(0, 4).map((warning) => (
                    <li key={warning}>{warning}</li>
                  ))}
                </ul>
              )}
            </div>
            <div className='flex shrink-0 items-center gap-2'>
              {cleanupOperation.canCancel && (
                <Button
                  size='sm'
                  variant='outline'
                  className='text-destructive hover:text-destructive'
                  onClick={() => void cancelCleanupOperation(cleanupOperation.id)}
                >
                  取消清理
                </Button>
              )}
              {cleanupFinished && (
                <Button size='sm' variant='ghost' onClick={clearTrackedCleanupOperation}>
                  收起
                </Button>
              )}
            </div>
          </div>
        </div>
      )}

      {recentTrackedJobs.length > 0 && (
        <div className='space-y-2'>
          {recentTrackedJobs.map((job) => (
            <OperationProgressCard
              key={job.id}
              job={job}
              title={getOperationJobTitle(job)}
              dismissible
            />
          ))}
        </div>
      )}

      <Card className='sessions-card gap-0 overflow-hidden py-0'>
        <div className='flex flex-col gap-2 border-b px-3 py-2.5 sm:gap-3 sm:px-5 sm:py-4 xl:flex-row xl:items-center'>
          <div className='flex flex-1 items-center gap-1.5 sm:flex-wrap sm:gap-2'>
            <SearchInput
              value={sessionSearch}
              onChange={setSessionSearch}
              placeholder='搜索直播间、房间号、会话或文件路径'
              className='min-w-0 flex-1 sm:w-80 sm:flex-none'
            />
            <Select
              value={sessionState}
              onValueChange={(value) => {
                stateRef.current.currentPage = 1
                setCurrentPage(1)
                setSessionState(value)
              }}
            >
              <SelectTrigger className='w-[96px] shrink-0 sm:w-[132px]' aria-label='录制会话状态筛选'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='all'>全部状态</SelectItem>
                <SelectItem value='active'>进行中</SelectItem>
                <SelectItem value='completed'>已完成</SelectItem>
                <SelectItem value='failed'>失败</SelectItem>
                <SelectItem value='stopped'>已停止</SelectItem>
              </SelectContent>
            </Select>
            {(sessionSearch.trim() !== '' || sessionState !== 'all') && (
              <Button
                variant='ghost'
                className='hidden px-2.5 sm:inline-flex'
                onClick={() => {
                  setSessionSearch('')
                  setSessionState('all')
                  setCurrentPage(1)
                }}
              >
                重置
                <X className='size-3.5' />
              </Button>
            )}
          </div>

          <div className='flex flex-wrap items-center justify-between gap-x-3 gap-y-1.5 sm:gap-x-4 sm:gap-y-2'>
            <MetricChips
              items={[
                { label: '会话', value: totalSessionCount },
                { label: '活跃', value: activeSessionCount, tone: 'green' },
                { label: '分片', value: totalTaskCount },
                { label: '弹幕', value: totalDanmakuCount }
              ]}
            />
            <DropdownMenu>
              <DropdownMenuTrigger asChild>
                <Button variant='outline' className='h-8 px-2.5 sm:h-9 sm:px-3'>
                  <Trash2 className='size-4' />
                  清理工具
                  <ChevronDown className='size-3.5 opacity-60' />
                </Button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align='end'>
                <DropdownMenuItem
                  onClick={() => {
                    setConditionalFilter({ videoFileCondition: 'allMissing', taskStatuses: [] })
                    setConditionalOpen(true)
                  }}
                >
                  <Filter />
                  按条件清理
                </DropdownMenuItem>
                <DropdownMenuItem onClick={() => openDeleteDialog('empty-sessions')}>
                  <FolderX />
                  清理无分片会话
                </DropdownMenuItem>
                <DropdownMenuItem onClick={() => openDeleteDialog('missing-file-tasks')}>
                  <FileX />
                  清理无文件分片
                </DropdownMenuItem>
              </DropdownMenuContent>
            </DropdownMenu>
          </div>
        </div>

        <div className='min-h-0'>
          {loading && sessions.length === 0 ? (
            <div className='space-y-2 p-4'>
              {Array.from({ length: 6 }).map((_, index) => (
                <Skeleton key={index} className='h-14 rounded-lg' />
              ))}
            </div>
          ) : sessions.length === 0 ? (
            <div className='p-4'>
              <EmptyState
                title={totalSessionCount === 0 ? '暂无录制任务' : '没有匹配的录制会话'}
                actionText={
                  sessionSearch.trim() !== '' || sessionState !== 'all' ? '清除筛选' : undefined
                }
                onAction={
                  sessionSearch.trim() !== '' || sessionState !== 'all'
                    ? () => {
                        setSessionSearch('')
                        setSessionState('all')
                        setCurrentPage(1)
                      }
                    : undefined
                }
              />
            </div>
          ) : isMobile ? (
            <div className='session-card-list space-y-3 p-4'>
              {sessions.map((session) => (
                <article key={session.id} className='session-card min-w-0 overflow-hidden rounded-xl border bg-card p-3.5 sm:p-4'>
                  <div className='flex items-start gap-3'>
                    <Checkbox
                      className='mt-0.5'
                      aria-label={`选择会话 ${session.liveRoomTitle}`}
                      checked={isSessionSelected(session.id)}
                      onCheckedChange={(checked) => setSessionSelected(session.id, checked === true)}
                    />
                    <div className='min-w-0 flex-1'>
                      <div className='truncate text-sm font-semibold'>{session.liveRoomTitle}</div>
                      <div className='mt-0.5 truncate text-xs text-muted-foreground'>
                        {session.anchorName || '未知主播'} · {session.roomId}
                      </div>
                    </div>
                    <StatusBadge
                      size='sm'
                      label={session.isRecovering ? '恢复中' : sessionStatusLabelMap[session.status]}
                      status={session.status}
                      context='session'
                    />
                  </div>

                  <div className='mt-3 grid grid-cols-3 gap-px overflow-hidden rounded-lg border bg-border text-center'>
                    <div className='bg-muted/30 px-2 py-2'>
                      <div className='text-xs text-muted-foreground'>分片</div>
                      <div className='mt-0.5 text-sm font-semibold tabular-nums'>{session.segmentCount}</div>
                    </div>
                    <div className='bg-muted/30 px-2 py-2'>
                      <div className='text-xs text-muted-foreground'>弹幕</div>
                      <div className='mt-0.5 text-sm font-semibold tabular-nums'>
                        {session.totalDanmakuMessageCount}
                      </div>
                    </div>
                    <div className='bg-muted/30 px-2 py-2'>
                      <div className='text-xs text-muted-foreground'>大小</div>
                      <div className='mt-0.5 text-sm font-semibold tabular-nums'>
                        {formatFileSize(session.totalFileSizeBytes)}
                      </div>
                    </div>
                  </div>

                  <div className='mt-2.5 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-muted-foreground'>
                    <span>{formatDate(session.startedAt || session.createdAt)}</span>
                    <span>{saveModeLabelMap[session.saveMode]}</span>
                    <span>{outputFormatLabelMap[session.outputFormat]}</span>
                    {session.isRecovering && (
                      <span className='text-amber-600 dark:text-amber-400'>自动重试中</span>
                    )}
                  </div>

                  <div className='data-card__actions mt-3 flex items-center gap-2'>
                    <Button size='sm' className='flex-1' onClick={() => openSessionDetail(session)}>
                      查看
                    </Button>
                    <Button size='sm' variant='outline' onClick={() => setSheetSession(session)}>
                      分片 {session.segmentCount}
                    </Button>
                    {renderSessionActionsMenu(session)}
                  </div>
                </article>
              ))}
            </div>
          ) : (
            <div className='overflow-x-auto'>
              <Table className='w-full min-w-[940px] table-fixed'>
                <TableHeader>
                  <TableRow className='bg-muted/30 hover:bg-muted/30'>
                    <TableHead className='w-10 ps-4'>
                      <Checkbox
                        aria-label='全选当前页会话'
                        checked={
                          sessions.length > 0 &&
                          sessions.every((session) => isSessionSelected(session.id))
                            ? true
                            : sessions.some((session) => isSessionSelected(session.id))
                              ? 'indeterminate'
                              : false
                        }
                        onCheckedChange={(checked) => {
                          if (checked === true) {
                            setSelectedSessionIds((prev) => [
                              ...prev,
                              ...sessions
                                .filter((session) => !prev.includes(session.id))
                                .map((session) => session.id)
                            ])
                          } else {
                            setSelectedSessionIds((prev) =>
                              prev.filter((id) => !sessions.some((session) => session.id === id))
                            )
                          }
                        }}
                      />
                    </TableHead>
                    <TableHead className='w-[25%]'>会话</TableHead>
                    <TableHead className='w-[104px]'>状态</TableHead>
                    <TableHead className='w-[160px]'>分片进度</TableHead>
                    <TableHead className='w-[104px]'>弹幕 / 大小</TableHead>
                    <TableHead className='w-[156px]'>开始时间</TableHead>
                    <TableHead className='w-[176px] pe-4 text-right'>操作</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {sessions.map((session) => {
                    return (
                      <TableRow key={session.id} className='session-panel group align-middle'>
                        <TableCell className='ps-4'>
                          <Checkbox
                            aria-label={`选择会话 ${session.liveRoomTitle}`}
                            checked={isSessionSelected(session.id)}
                            onCheckedChange={(checked) =>
                              setSessionSelected(session.id, checked === true)
                            }
                          />
                        </TableCell>
                        <TableCell>
                          <div className='min-w-0'>
                            <div className='flex items-center gap-2'>
                              <button
                                type='button'
                                className='truncate text-left text-sm font-medium hover:underline'
                                onClick={() => openSessionDetail(session)}
                              >
                                {session.liveRoomTitle}
                              </button>
                              {session.isRecovering && (
                                <StatusBadge size='sm' label='恢复中' status='retrying' />
                              )}
                            </div>
                            <div className='mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-0.5 text-xs text-muted-foreground'>
                              <span>{session.anchorName || '未知主播'}</span>
                              <span className='font-mono'>
                                {session.roomId} · #{session.id.slice(0, 6)}
                              </span>
                              <span>{saveModeLabelMap[session.saveMode]}</span>
                              <span>{outputFormatLabelMap[session.outputFormat]}</span>
                            </div>
                          </div>
                        </TableCell>
                        <TableCell className='whitespace-nowrap'>
                          <StatusBadge
                            size='sm'
                            label={sessionStatusLabelMap[session.status]}
                            status={session.status}
                            context='session'
                          />
                        </TableCell>
                        <TableCell>
                          <div className='space-y-1.5 text-xs'>
                            <div className='flex items-center justify-between gap-2'>
                              <span className='text-muted-foreground'>分片</span>
                              <span className='font-medium tabular-nums'>{session.segmentCount}</span>
                            </div>
                            <div className='h-1.5 overflow-hidden rounded-full bg-muted'>
                              <div
                                className='h-full rounded-full bg-primary/80 transition-all'
                                style={{
                                  width: `${
                                    session.uploadedSegmentCount <= 0
                                      ? 0
                                      : Math.max(
                                          6,
                                          Math.min(
                                            100,
                                            Math.round(
                                              (session.uploadedSegmentCount /
                                                Math.max(1, session.segmentCount)) *
                                                100
                                            )
                                          )
                                        )
                                  }%`
                                }}
                              />
                            </div>
                            <div className='flex items-center justify-between gap-2 text-xs text-muted-foreground'>
                              <span>
                                上传 {session.uploadedSegmentCount}/{session.segmentCount}
                              </span>
                              {session.failedUploadSegmentCount > 0 && (
                                <span className='text-destructive'>
                                  失败 {session.failedUploadSegmentCount}
                                </span>
                              )}
                            </div>
                          </div>
                        </TableCell>
                        <TableCell className='text-xs whitespace-nowrap text-muted-foreground'>
                          <div className='tabular-nums'>{session.totalDanmakuMessageCount} 条</div>
                          <div className='mt-0.5 tabular-nums'>
                            {formatFileSize(session.totalFileSizeBytes)}
                          </div>
                        </TableCell>
                        <TableCell className='text-xs whitespace-nowrap text-muted-foreground'>
                          <div>{formatDate(session.startedAt || session.createdAt)}</div>
                          {session.endedAt && (
                            <div className='mt-0.5 text-xs'>
                              至 {formatDate(session.endedAt)}
                            </div>
                          )}
                        </TableCell>
                        <TableCell className='pe-4 whitespace-nowrap'>
                          <div className='flex items-center justify-end gap-1'>
                            <Button
                              size='sm'
                              variant='outline'
                              onClick={() => setSheetSession(session)}
                            >
                              分片 {session.segmentCount}
                            </Button>
                            <Button size='sm' onClick={() => openSessionDetail(session)}>
                              查看
                            </Button>
                            {renderSessionActionsMenu(session)}
                          </div>
                        </TableCell>
                      </TableRow>
                    )
                  })}
                </TableBody>
              </Table>
            </div>
          )}
        </div>

        <div className='border-t px-4 py-3'>
          <div className='flex flex-col items-center justify-between gap-2 sm:flex-row'>
            <span className='text-xs text-muted-foreground tabular-nums'>
              当前页 {sessions.length} / 共 {totalCount}
            </span>
            <PaginationBar
              page={safePage}
              totalPages={totalPages}
              onPageChange={handlePageChange}
            />
          </div>
        </div>
      </Card>

      <Sheet
        open={Boolean(sheetSession)}
        onOpenChange={(open) => {
          if (!open) setSheetSession(null)
        }}
      >
        <SheetContent
          side='right'
          className='flex w-full flex-col gap-0 p-0 sm:max-w-4xl'
        >
          <SheetHeader className='border-b px-5 py-4 text-start'>
            <SheetTitle className='text-base'>
              {sheetSelectedSession ? sheetSelectedSession.liveRoomTitle : '分片列表'}
            </SheetTitle>
            <SheetDescription>
              {sheetSelectedSession
                ? `${sheetSelectedSession.anchorName || '未知主播'} · 分片 ${sheetSelectedSession.segmentCount} 个 · 已选分片 ${selectedTasks.length} 个`
                : ''}
            </SheetDescription>
          </SheetHeader>

          {sheetSelectedSession && (
            <div className='flex-1 space-y-4 overflow-y-auto px-5 py-4'>
              <div className='grid grid-cols-2 gap-px overflow-hidden rounded-xl border bg-border sm:grid-cols-4'>
                {[
                  ['会话状态', sheetSelectedSession.isRecovering ? '恢复中' : sessionStatusLabelMap[sheetSelectedSession.status]],
                  ['分片数量', String(sheetSelectedSession.segmentCount)],
                  ['总大小', formatFileSize(sheetSelectedSession.totalFileSizeBytes)],
                  ['弹幕事件', String(sheetSelectedSession.totalDanmakuMessageCount)]
                ].map(([label, value]) => (
                  <div key={label} className='bg-card px-3.5 py-3'>
                    <div className='text-xs text-muted-foreground'>{label}</div>
                    <div className='mt-0.5 text-[13px] font-medium'>{value}</div>
                  </div>
                ))}
              </div>

              {sheetSelectedSession.isRecovering && (
                <Alert variant='info'>
                  <Info />
                  <AlertTitle>录制连接正在自动恢复</AlertTitle>
                  <AlertDescription>
                    {sheetSelectedSession.recoveryReason ||
                      '系统会在直播仍在线时持续重试，并保留当前会话。'}
                  </AlertDescription>
                </Alert>
              )}

              {isMobile ? (
                renderTaskCards(sheetSelectedSession)
              ) : (
                <div className='overflow-x-auto rounded-xl border'>
                  <Table className='min-w-[860px]'>
                    <TableHeader>
                      <TableRow className='bg-muted/30 hover:bg-muted/30'>
                        <TableHead className='w-9' />
                        <TableHead className='w-16'>分片</TableHead>
                        <TableHead className='w-[180px]'>状态</TableHead>
                        <TableHead className='w-[92px]'>上传</TableHead>
                        <TableHead className='w-[86px]'>清晰度</TableHead>
                        <TableHead className='min-w-[200px]'>输出文件</TableHead>
                        <TableHead className='w-[140px]'>开始时间</TableHead>
                        <TableHead className='w-14'>时长</TableHead>
                        <TableHead className='w-[110px] text-end'>操作</TableHead>
                      </TableRow>
                    </TableHeader>
                    <TableBody>
                      {sheetSelectedSession.tasks.map((task) => (
                        <TableRow key={task.id}>
                          <TableCell>
                            <Checkbox
                              aria-label={`选择分片 ${task.segmentIndex}`}
                              disabled={!isDeletableTask(task)}
                              checked={Boolean(selectedTaskMap[task.id])}
                              onCheckedChange={(checked) =>
                                setTaskSelected(sheetSelectedSession, task, checked === true)
                              }
                            />
                          </TableCell>
                          <TableCell className='font-mono text-xs'>#{task.segmentIndex}</TableCell>
                          <TableCell>
                            <div className='space-y-1.5'>
                              <StatusBadge
                                size='sm'
                                label={taskStatusLabelMap[task.status]}
                                status={task.status}
                                context='task'
                              />
                              {hasPostProcess(task) && <TaskProgress task={task} />}
                            </div>
                          </TableCell>
                          <TableCell>
                            {task.uploadStatus !== undefined && task.uploadStatus !== null ? (
                              <StatusBadge
                                size='sm'
                                label={
                                  uploadStatusLabelMap[task.uploadStatus] ??
                                  String(task.uploadStatus)
                                }
                                status={task.uploadStatus}
                                context='upload'
                              />
                            ) : (
                              <span className='text-xs text-muted-foreground'>-</span>
                            )}
                          </TableCell>
                          <TableCell className='text-xs'>
                            {formatQualityLabel(task.preferredQuality)}
                          </TableCell>
                          <TableCell className='font-mono text-xs break-all text-muted-foreground'>
                            {task.outputFilePath || '-'}
                          </TableCell>
                          <TableCell className='text-xs text-muted-foreground'>
                            {formatDate(task.startedAt || task.createdAt)}
                          </TableCell>
                          <TableCell className='text-xs'>{formatDuration(task.durationSeconds)}</TableCell>
                          <TableCell>
                            <div className='flex items-center justify-end gap-1'>
                              <Button size='sm' variant='outline' onClick={() => openDetail(task)}>
                                查看
                              </Button>
                              {renderTaskActionsMenu(sheetSelectedSession, task)}
                            </div>
                          </TableCell>
                        </TableRow>
                      ))}
                    </TableBody>
                  </Table>
                </div>
              )}
            </div>
          )}

          <SheetFooter className='flex-row justify-end gap-2 border-t px-5 py-3.5'>
            <Button variant='ghost' onClick={() => setSheetSession(null)}>
              关闭
            </Button>
            {sheetSelectedSession && (
              <Button onClick={() => openSessionDetail(sheetSelectedSession)}>查看会话详情</Button>
            )}
          </SheetFooter>
        </SheetContent>
      </Sheet>

      {/* Delete dialog */}
      <Dialog
        open={deleteDialog.open}
        onOpenChange={(open) => {
          if (deleting) return
          setDeleteDialog((prev) => ({ ...prev, open }))
        }}
      >
        <DialogContent className='sm:max-w-[500px]'>
          <DialogHeader>
            <DialogTitle>{deleteTitle[deleteDialog.mode]}</DialogTitle>
            <DialogDescription>{deleteLead}</DialogDescription>
          </DialogHeader>

          <DialogFooter>
            <Button
              variant='outline'
              disabled={deleting}
              onClick={() => setDeleteDialog((prev) => ({ ...prev, open: false }))}
            >
              取消
            </Button>
            <Button variant='outline' disabled={deleting} onClick={() => void confirmDelete(false)}>
              {deleting && <Loader2 className='animate-spin' />}
              仅删记录
            </Button>
            <Button variant='destructive' disabled={deleting} onClick={() => void confirmDelete(true)}>
              {deleting && <Loader2 className='animate-spin' />}
              记录 + 文件
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {/* Conditional cleanup dialog */}
      <Dialog open={conditionalOpen} onOpenChange={setConditionalOpen}>
        <DialogContent className='sm:max-w-[500px]'>
          <DialogHeader>
            <DialogTitle>按条件清理录制会话</DialogTitle>
            <DialogDescription>
              会话下所有分片都满足所选条件时才会命中删除；空会话请用“清理无分片会话”。
            </DialogDescription>
          </DialogHeader>

          <div className='space-y-4'>
            <div className='space-y-2'>
              <Label>视频文件条件</Label>
              <Select
                value={conditionalFilter.videoFileCondition}
                onValueChange={(value) =>
                  setConditionalFilter((prev) => ({
                    ...prev,
                    videoFileCondition: value as CleanupVideoFileCondition
                  }))
                }
              >
                <SelectTrigger className='w-full'>
                  <SelectValue placeholder='请选择文件条件' />
                </SelectTrigger>
                <SelectContent>
                  {conditionalVideoFileOptions.map((option) => (
                    <SelectItem key={option.value} value={option.value}>
                      {option.label}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>

            <div className='space-y-2'>
              <Label>按分片状态筛选（可多选，为空则不限）</Label>
              <div className='flex flex-wrap gap-3 rounded-lg border p-3'>
                {conditionalTaskStatusOptions.map((option) => (
                  <label key={option.value} className='flex items-center gap-1.5 text-sm'>
                    <Checkbox
                      checked={conditionalFilter.taskStatuses.includes(option.value)}
                      onCheckedChange={(checked) =>
                        setConditionalFilter((prev) => ({
                          ...prev,
                          taskStatuses: checked
                            ? [...prev.taskStatuses, option.value]
                            : prev.taskStatuses.filter((item) => item !== option.value)
                        }))
                      }
                    />
                    {option.label}
                  </label>
                ))}
              </div>
            </div>
          </div>

          <DialogFooter>
            <Button variant='outline' onClick={() => setConditionalOpen(false)}>
              取消
            </Button>
            <Button
              variant='destructive'
              disabled={
                conditionalFilter.videoFileCondition === 'any' &&
                conditionalFilter.taskStatuses.length === 0
              }
              onClick={() => {
                if (
                  conditionalFilter.videoFileCondition === 'any' &&
                  conditionalFilter.taskStatuses.length === 0
                ) {
                  toast.warning('请至少选择一个筛选条件，避免清空全部会话')
                  return
                }
                setConditionalOpen(false)
                openDeleteDialog('conditional-sessions')
              }}
            >
              下一步
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      <ConfirmDialog
        open={Boolean(stopConfirmSession)}
        onOpenChange={(open) => {
          if (!open && !stoppingSessionId) setStopConfirmSession(null)
        }}
        title='停止录制会话'
        desc={
          stopConfirmSession
            ? `确认立即停止「${stopConfirmSession.liveRoomTitle}」的当前录制会话吗？停止后当前分片将立即结束并封包。`
            : ''
        }
        confirmText='确认停止'
        cancelBtnText='取消'
        destructive
        isLoading={Boolean(stopConfirmSession && stoppingSessionId === stopConfirmSession.id)}
        handleConfirm={async () => {
          if (!stopConfirmSession) return
          await stopSession(stopConfirmSession)
          setStopConfirmSession(null)
        }}
        className='sm:max-w-md'
      />
    </Main>
  )
}
