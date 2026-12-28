import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import { AlertCircle, ArrowRight, MoreHorizontal, RefreshCw, Search } from 'lucide-react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import { Main } from '@/components/layout/main'
import { MetricChips, PageHeader } from '@/components/page-header'
import { EmptyState } from '@/components/empty-state'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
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
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow
} from '@/components/ui/table'
import type { TranscodeTaskItem } from '@/types'
import { formatQualityLabel, outputFormatLabelMap, taskStatusLabelMap } from '@/types'
import { formatDate, formatFileSize } from '@/lib/format'

function resolveStageLabel(item: TranscodeTaskItem) {
  if (item.task.postProcessStage) {
    return item.task.postProcessStage
  }

  if (item.canManualTranscode) {
    return '可手动转码'
  }

  return taskStatusLabelMap[item.task.status] ?? String(item.task.status)
}

function mergeItems(previousItems: TranscodeTaskItem[], nextItems: TranscodeTaskItem[]) {
  const previousById = new Map(previousItems.map((item) => [item.task.id, item]))
  return nextItems.map((item) => {
    const previous = previousById.get(item.task.id)
    return previous && JSON.stringify(previous) === JSON.stringify(item) ? previous : item
  })
}

export function TranscodeTasksPage() {
  const navigate = useNavigate()
  const [initialLoading, setInitialLoading] = useState(false)
  const [refreshing, setRefreshing] = useState(false)
  const [transcodeStartingTaskId, setTranscodeStartingTaskId] = useState<string | null>(null)
  const [loadError, setLoadError] = useState('')
  const [items, setItems] = useState<TranscodeTaskItem[]>([])
  const [taskSearch, setTaskSearch] = useState('')
  const [taskState, setTaskState] = useState('all')

  const requestInFlight = useRef(false)
  const itemsRef = useRef<TranscodeTaskItem[]>([])
  itemsRef.current = items

  const loadItems = useCallback(async (background = false) => {
    if (requestInFlight.current) {
      return
    }

    requestInFlight.current = true
    const isInitial = !background && itemsRef.current.length === 0
    setInitialLoading(isInitial)
    setRefreshing(!isInitial)
    if (!background) {
      setLoadError('')
    }

    try {
      const { data } = await apiClient.get<TranscodeTaskItem[]>('/transcode-tasks')
      setItems((prev) => mergeItems(prev, data))
    } catch (error) {
      setLoadError(getApiErrorMessage(error, '转码任务加载失败，请稍后重试。'))
    } finally {
      requestInFlight.current = false
      setInitialLoading(false)
      setRefreshing(false)
    }
  }, [])

  useEffect(() => {
    void loadItems()
    const timer = window.setInterval(() => {
      if (document.visibilityState === 'visible') {
        void loadItems(true)
      }
    }, 15000)

    return () => window.clearInterval(timer)
  }, [loadItems])

  const activeCount = items.filter((item) => Boolean(item.task.postProcessStage)).length
  const manualCount = items.filter((item) => item.canManualTranscode).length

  const filteredItems = useMemo(() => {
    const keyword = taskSearch.trim().toLowerCase()
    return items.filter((item) => {
      const matchesKeyword =
        !keyword ||
        [
          item.task.liveRoomTitle,
          item.task.recordSessionId,
          item.task.id,
          item.sourceFilePath,
          item.result?.filePath,
          item.task.outputFilePath
        ].some((value) => String(value || '').toLowerCase().includes(keyword))
      const matchesState =
        taskState === 'all' ||
        (taskState === 'processing' && Boolean(item.task.postProcessStage)) ||
        (taskState === 'manual' && item.canManualTranscode) ||
        (taskState === 'completed' && !item.task.postProcessStage && !item.canManualTranscode)
      return matchesKeyword && matchesState
    })
  }, [items, taskSearch, taskState])

  async function startManualTranscode(taskId: string) {
    setTranscodeStartingTaskId(taskId)

    try {
      await apiClient.post(`/record-tasks/${taskId}/transcode`)
      toast.success('已开始手动转码，请稍后刷新查看进度。')
      await loadItems(true)
    } catch (error) {
      toast.error(getApiErrorMessage(error, '手动转码启动失败。'))
    } finally {
      setTranscodeStartingTaskId(null)
    }
  }

  function openTask(taskId: string) {
    void navigate({ to: '/record-tasks/$id', params: { id: taskId } })
  }

  function openSession(sessionId: string) {
    void navigate({ to: '/record-sessions/$id', params: { id: sessionId } })
  }

  function clearFilters() {
    setTaskSearch('')
    setTaskState('all')
  }

  return (
    <Main className='space-y-6'>
      <PageHeader
        title='转码任务'
        actions={
          <Button
            variant='outline'
            disabled={refreshing}
            onClick={() => void loadItems(false)}
          >
            <RefreshCw className={refreshing ? 'animate-spin' : 'size-4'} />
            刷新
          </Button>
        }
      />

      {loadError && (
        <Alert variant='destructive'>
          <AlertCircle className='size-4' />
          <AlertTitle>加载失败</AlertTitle>
          <AlertDescription>{loadError}</AlertDescription>
        </Alert>
      )}

      <Card className='gap-0 overflow-hidden py-0'>
        <div className='flex flex-col gap-3 border-b px-5 py-4 xl:flex-row xl:items-center'>
          <div className='flex flex-1 flex-wrap items-center gap-2'>
            <div className='relative w-full sm:w-80'>
              <Search className='pointer-events-none absolute top-1/2 inset-s-2.5 size-4 -translate-y-1/2 text-muted-foreground' />
              <Input
                value={taskSearch}
                onChange={(event) => setTaskSearch(event.target.value)}
                placeholder='搜索直播间、会话、任务或文件路径'
                className='ps-8'
              />
            </div>
            <Select value={taskState} onValueChange={setTaskState}>
              <SelectTrigger className='w-[132px]' aria-label='转码状态筛选'>
                <SelectValue placeholder='全部状态' />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='all'>全部状态</SelectItem>
                <SelectItem value='processing'>处理中</SelectItem>
                <SelectItem value='manual'>可手动转码</SelectItem>
                <SelectItem value='completed'>已结束</SelectItem>
              </SelectContent>
            </Select>
          </div>
          <MetricChips
            items={[
              { label: '任务', value: items.length },
              { label: '处理中', value: activeCount, tone: 'blue' },
              { label: '可手动', value: manualCount, tone: 'amber' }
            ]}
          />
        </div>

        {initialLoading && items.length === 0 ? (
          <div className='space-y-2 p-4'>
            {Array.from({ length: 6 }).map((_, index) => (
              <div key={index} className='h-14 animate-pulse rounded-lg bg-muted' />
            ))}
          </div>
        ) : filteredItems.length === 0 ? (
          <div className='p-4'>
            <EmptyState
              title={items.length === 0 ? '当前没有转码任务' : '没有匹配的转码任务'}
              actionText={items.length > 0 ? '清除筛选' : undefined}
              onAction={items.length > 0 ? clearFilters : undefined}
            />
          </div>
        ) : (
          <div className='overflow-x-auto'>
            <Table className='w-full min-w-[920px] table-fixed'>
              <TableHeader>
                <TableRow className='bg-muted/30 hover:bg-muted/30'>
                  <TableHead className='w-[20%] ps-4'>任务</TableHead>
                  <TableHead className='w-[84px]'>规格</TableHead>
                  <TableHead className='w-[18%]'>当前阶段</TableHead>
                  <TableHead className='w-[34%]'>输入 / 输出</TableHead>
                  <TableHead className='w-[132px]'>更新时间</TableHead>
                  <TableHead className='w-[92px] pe-4 text-right'>操作</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {filteredItems.map((row) => {
                  const progress = row.task.postProcessProgressPercent
                  const hasProgress = typeof progress === 'number' && Number.isFinite(progress)
                  return (
                    <TableRow key={row.task.id} className='align-middle'>
                      <TableCell className='ps-4'>
                        <div className='text-sm font-medium'>{row.task.liveRoomTitle}</div>
                        <div className='mt-0.5 flex flex-wrap items-center gap-1.5 text-xs text-muted-foreground'>
                          <span>会话 {row.task.recordSessionId.slice(0, 8)}</span>
                          <span className='rounded bg-muted px-1.5 py-0.5 font-mono text-xs'>
                            #{row.task.segmentIndex}
                          </span>
                        </div>
                      </TableCell>
                      <TableCell>
                        <div className='text-xs font-medium'>
                          {formatQualityLabel(row.task.preferredQuality)}
                        </div>
                        <div className='mt-0.5 text-xs text-muted-foreground'>
                          {outputFormatLabelMap[row.task.outputFormat]}
                        </div>
                      </TableCell>
                      <TableCell>
                        <div className='max-w-[190px] space-y-1.5'>
                          <div className='truncate text-[13px] font-medium' title={resolveStageLabel(row)}>
                            {resolveStageLabel(row)}
                          </div>
                          {(hasProgress || row.task.postProcessDetail) && (
                            <>
                              <div className='h-1.5 w-full overflow-hidden rounded-full bg-muted'>
                                <div
                                  className='h-full rounded-full bg-primary transition-all'
                                  style={{
                                    width: `${hasProgress ? Math.max(0, Math.min(100, progress!)) : 30}%`
                                  }}
                                />
                              </div>
                              <div className='truncate text-xs text-muted-foreground tabular-nums'>
                                {hasProgress
                                  ? `${progress!.toFixed(0)}%`
                                  : row.task.postProcessDetail}
                              </div>
                            </>
                          )}
                        </div>
                      </TableCell>
                      <TableCell>
                        <div className='space-y-1 font-mono text-xs'>
                          <div className='flex items-start gap-1.5 text-muted-foreground'>
                            <span className='mt-0.5 shrink-0 rounded bg-muted px-1 text-xs font-sans text-muted-foreground'>
                              入
                            </span>
                            <span className='break-all'>{row.sourceFilePath || '-'}</span>
                          </div>
                          <div className='flex items-start gap-1.5'>
                            <span className='mt-0.5 shrink-0 rounded bg-primary/10 px-1 text-xs font-sans text-primary'>
                              出
                            </span>
                            <span className='break-all'>
                              {row.result?.filePath || row.task.outputFilePath || '-'}
                            </span>
                          </div>
                          <div className='flex items-center gap-1 text-xs text-muted-foreground'>
                            <ArrowRight className='size-3' />
                            {formatFileSize(row.result?.fileSizeBytes)}
                          </div>
                        </div>
                      </TableCell>
                      <TableCell className='text-xs whitespace-nowrap text-muted-foreground'>
                        {formatDate(row.task.endedAt || row.task.startedAt || row.task.createdAt)}
                      </TableCell>
                      <TableCell className='pe-4'>
                        <div className='flex items-center justify-end gap-1'>
                          <Button size='sm' variant='outline' onClick={() => openTask(row.task.id)}>
                            查看
                          </Button>
                          <DropdownMenu>
                            <DropdownMenuTrigger asChild>
                              <Button
                                size='sm'
                                variant='ghost'
                                className='size-7 px-0'
                                aria-label='转码任务操作'
                              >
                                <MoreHorizontal />
                              </Button>
                            </DropdownMenuTrigger>
                            <DropdownMenuContent align='end'>
                              <DropdownMenuItem onClick={() => openSession(row.task.recordSessionId)}>
                                查看会话
                              </DropdownMenuItem>
                              {row.canManualTranscode && (
                                <DropdownMenuItem
                                  disabled={transcodeStartingTaskId === row.task.id}
                                  onClick={() => void startManualTranscode(row.task.id)}
                                >
                                  手动转码
                                </DropdownMenuItem>
                              )}
                            </DropdownMenuContent>
                          </DropdownMenu>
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
    </Main>
  )
}
