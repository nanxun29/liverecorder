import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import {
  ArrowRight,
  FileVideo,
  Layers,
  Loader2,
  MoreHorizontal,
  Play,
  RefreshCw,
  RotateCcw,
  X
} from 'lucide-react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import { useIsMobile } from '@/hooks/use-mobile'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { Main } from '@/components/layout/main'
import { MetricChips, PageHeader } from '@/components/page-header'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { EmptyState } from '@/components/empty-state'
import { HintTooltip, LoadErrorAlert } from '@/components/page-error-alert'
import { SearchInput } from '@/components/search-input'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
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
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow
} from '@/components/ui/table'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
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
  const isMobile = useIsMobile()
  const { submitJob } = useJobSubmission()
  const [initialLoading, setInitialLoading] = useState(false)
  const [refreshing, setRefreshing] = useState(false)
  const [startingTaskIds, setStartingTaskIds] = useState<Set<string>>(() => new Set())
  const [resumingAll, setResumingAll] = useState(false)
  const [resumeConfirmOpen, setResumeConfirmOpen] = useState(false)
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
      setLoadError(getApiErrorMessage(error, '转码任务加载失败，请稍后重试'))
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
  const hasFilters = Boolean(taskSearch.trim()) || taskState !== 'all'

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
    setStartingTaskIds((prev) => {
      if (prev.has(taskId)) return prev
      const next = new Set(prev)
      next.add(taskId)
      return next
    })

    try {
      const job = await submitJob(`/record-tasks/${taskId}/transcode`, undefined, {
        successMessage: '手动转码已提交到后台，可在顶部进度栏查看进度或取消',
        onSettled: () => {
          void loadItems(true)
        }
      })
      if (job !== null) {
        void loadItems(true)
      }
    } finally {
      setStartingTaskIds((prev) => {
        if (!prev.has(taskId)) return prev
        const next = new Set(prev)
        next.delete(taskId)
        return next
      })
    }
  }

  async function resumeAllTranscodes() {
    setResumeConfirmOpen(false)
    setResumingAll(true)

    try {
      const job = await submitJob('/recovery/finalizations/resume-all', undefined, {
        successMessage: '已提交批量恢复中断转码任务',
        onSettled: () => {
          void loadItems(true)
        }
      })
      if (job !== null) {
        void loadItems(true)
      }
    } finally {
      setResumingAll(false)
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
    <Main className='space-y-4 sm:space-y-6'>
      <PageHeader
        title='转码任务'
        actions={
          <>
            <Button
              variant='outline'
              className='size-8 px-0 sm:h-9 sm:w-auto sm:px-3'
              disabled={refreshing}
              onClick={() => void loadItems(false)}
            >
              <RefreshCw className={refreshing ? 'size-4 animate-spin' : 'size-4'} />
              <span className='sr-only sm:not-sr-only'>刷新</span>
            </Button>
            <HintTooltip
              content={manualCount === 0 ? '当前没有可手动恢复的中断转码任务' : undefined}
            >
              <Button
                variant='outline'
                className='h-8 px-2.5 sm:h-9 sm:px-3'
                disabled={resumingAll || manualCount === 0}
                onClick={() => setResumeConfirmOpen(true)}
              >
                {resumingAll ? (
                  <Loader2 className='size-4 animate-spin' />
                ) : (
                  <RotateCcw className='size-4' />
                )}
                <span>
                  恢复<span className='sr-only sm:not-sr-only'>全部</span>中断转码
                  {manualCount > 0 ? ` (${manualCount})` : ''}
                </span>
              </Button>
            </HintTooltip>
          </>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={() => void loadItems(false)}
          retrying={refreshing}
        />
      )}

      <Card className='gap-0 overflow-hidden py-0'>
        <div className='flex flex-col gap-2 border-b px-3 py-2.5 sm:gap-3 sm:px-5 sm:py-4 xl:flex-row xl:items-center'>
          <div className='flex flex-1 items-center gap-1.5 sm:flex-wrap sm:gap-2'>
            <SearchInput
              value={taskSearch}
              onChange={setTaskSearch}
              placeholder='搜索直播间、会话、任务或文件路径'
              className='min-w-0 flex-1 sm:w-80 sm:flex-none'
            />
            <Select value={taskState} onValueChange={setTaskState}>
              <SelectTrigger className='w-[106px] shrink-0 sm:w-[132px]' aria-label='转码状态筛选'>
                <SelectValue placeholder='全部状态' />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='all'>全部状态</SelectItem>
                <SelectItem value='processing'>处理中</SelectItem>
                <SelectItem value='manual'>可手动转码</SelectItem>
                <SelectItem value='completed'>已结束</SelectItem>
              </SelectContent>
            </Select>
            {hasFilters && (
              <Button variant='ghost' onClick={clearFilters} className='hidden px-2.5 sm:inline-flex'>
                重置
                <X className='size-3.5' />
              </Button>
            )}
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
        ) : isMobile ? (
          <div className='grid min-w-0 gap-3 p-3 sm:p-4'>
            {filteredItems.map((row) => {
              const progress = row.task.postProcessProgressPercent
              const hasProgress = typeof progress === 'number' && Number.isFinite(progress)
              const errorText = row.task.errorMessage || row.result?.errorMessage
              const starting = startingTaskIds.has(row.task.id)
              return (
                <article
                  key={row.task.id}
                  className='transcode-card grid min-w-0 gap-3 overflow-hidden rounded-xl border bg-card p-3.5 sm:p-4'
                >
                  <div className='flex min-w-0 items-start justify-between gap-2'>
                    <div className='min-w-0 flex-1'>
                      <div className='text-sm font-semibold break-words'>
                        {row.task.liveRoomTitle}
                      </div>
                      <div className='mt-1 flex flex-wrap items-center gap-1.5 text-xs text-muted-foreground'>
                        <span>会话 {row.task.recordSessionId.slice(0, 8)}</span>
                        <span className='rounded bg-muted px-1.5 py-0.5 font-mono text-xs'>
                          #{row.task.segmentIndex}
                        </span>
                        <span>
                          {formatQualityLabel(row.task.preferredQuality)} ·{' '}
                          {outputFormatLabelMap[row.task.outputFormat]}
                        </span>
                      </div>
                    </div>
                  </div>

                  <div className='min-w-0 space-y-1.5'>
                    <div className='flex min-w-0 items-center justify-between gap-2 text-xs'>
                      <span className='min-w-0 truncate font-medium'>{resolveStageLabel(row)}</span>
                      {hasProgress && (
                        <span className='shrink-0 text-muted-foreground tabular-nums'>
                          {progress!.toFixed(0)}%
                        </span>
                      )}
                    </div>
                    {(hasProgress || row.task.postProcessDetail) && (
                      <>
                        <div className='h-1.5 w-full overflow-hidden rounded-full bg-muted'>
                          {hasProgress ? (
                            <div
                              className='h-full rounded-full bg-primary transition-all'
                              style={{
                                width: `${Math.max(0, Math.min(100, progress!))}%`
                              }}
                            />
                          ) : (
                            <div className='h-full w-2/5 animate-pulse rounded-full bg-primary/70' />
                          )}
                        </div>
                        {row.task.postProcessDetail && (
                          <div className='text-xs break-words text-muted-foreground'>
                            {row.task.postProcessDetail}
                          </div>
                        )}
                      </>
                    )}
                    {errorText && (
                      <div className='min-w-0 overflow-hidden rounded-lg bg-destructive/10 px-2.5 py-1.5 text-xs break-words text-destructive'>
                        {errorText}
                      </div>
                    )}
                  </div>

                  <div className='min-w-0 space-y-1.5 overflow-hidden rounded-lg bg-muted/40 p-3 font-mono text-xs'>
                    <div className='flex min-w-0 items-start gap-1.5 text-muted-foreground'>
                      <span className='mt-0.5 shrink-0 rounded bg-muted px-1 font-sans text-xs'>
                        入
                      </span>
                      <span className='min-w-0 flex-1 break-all'>{row.sourceFilePath || '--'}</span>
                    </div>
                    <div className='flex min-w-0 items-start gap-1.5'>
                      <span className='mt-0.5 shrink-0 rounded bg-primary/10 px-1 font-sans text-xs text-primary'>
                        出
                      </span>
                      <span className='min-w-0 flex-1 break-all'>
                        {row.result?.filePath || row.task.outputFilePath || '--'}
                      </span>
                    </div>
                    <div className='flex flex-wrap items-center justify-between gap-x-2 gap-y-1 pt-0.5 font-sans text-xs text-muted-foreground'>
                      <span className='inline-flex items-center gap-1'>
                        <ArrowRight className='size-3' />
                        {formatFileSize(row.result?.fileSizeBytes)}
                      </span>
                      <span className='tabular-nums'>
                        {formatDate(row.task.endedAt || row.task.startedAt || row.task.createdAt)}
                      </span>
                    </div>
                  </div>

                  <div className='flex items-center gap-2'>
                    <Button size='sm' variant='outline' className='flex-1' onClick={() => openTask(row.task.id)}>
                      查看分片
                    </Button>
                    <Button
                      size='sm'
                      variant='outline'
                      onClick={() => openSession(row.task.recordSessionId)}
                    >
                      会话
                    </Button>
                    {row.canManualTranscode && (
                      <Button
                        size='sm'
                        disabled={starting}
                        onClick={() => void startManualTranscode(row.task.id)}
                      >
                        {starting ? (
                          <Loader2 className='size-3.5 animate-spin' />
                        ) : (
                          <Play className='size-3.5' />
                        )}
                        手动转码
                      </Button>
                    )}
                  </div>
                </article>
              )
            })}
          </div>
        ) : (
          <div className='overflow-x-auto'>
            <Table className='w-full min-w-[960px] table-fixed'>
              <TableHeader>
                <TableRow className='bg-muted/30 hover:bg-muted/30'>
                  <TableHead className='w-[19%] ps-4'>任务</TableHead>
                  <TableHead className='w-[80px]'>规格</TableHead>
                  <TableHead className='w-[19%]'>当前阶段</TableHead>
                  <TableHead className='w-[31%]'>输入 / 输出</TableHead>
                  <TableHead className='w-[138px]'>更新时间</TableHead>
                  <TableHead className='w-[164px] pe-4 text-right'>操作</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {filteredItems.map((row) => {
                  const progress = row.task.postProcessProgressPercent
                  const hasProgress = typeof progress === 'number' && Number.isFinite(progress)
                  const errorText = row.task.errorMessage || row.result?.errorMessage
                  const starting = startingTaskIds.has(row.task.id)
                  return (
                    <TableRow key={row.task.id} className='align-top'>
                      <TableCell className='ps-4'>
                        <div className='line-clamp-2 text-sm leading-snug font-medium break-words' title={row.task.liveRoomTitle}>
                          {row.task.liveRoomTitle}
                        </div>
                        <div className='mt-1 flex flex-wrap items-center gap-1.5 text-xs text-muted-foreground'>
                          <span>会话 {row.task.recordSessionId.slice(0, 8)}</span>
                          <span className='rounded bg-muted px-1.5 py-0.5 font-mono text-xs'>
                            #{row.task.segmentIndex}
                          </span>
                        </div>
                      </TableCell>
                      <TableCell className='whitespace-nowrap'>
                        <div className='text-xs font-medium'>
                          {formatQualityLabel(row.task.preferredQuality)}
                        </div>
                        <div className='mt-0.5 text-xs text-muted-foreground'>
                          {outputFormatLabelMap[row.task.outputFormat]}
                        </div>
                      </TableCell>
                      <TableCell>
                        <div className='space-y-1.5'>
                          <div className='truncate text-[13px] font-medium' title={resolveStageLabel(row)}>
                            {resolveStageLabel(row)}
                          </div>
                          {(hasProgress || row.task.postProcessDetail) && (
                            <>
                              <div className='h-1.5 w-full overflow-hidden rounded-full bg-muted'>
                                {hasProgress ? (
                                  <div
                                    className='h-full rounded-full bg-primary transition-all'
                                    style={{
                                      width: `${Math.max(0, Math.min(100, progress!))}%`
                                    }}
                                  />
                                ) : (
                                  <div className='h-full w-2/5 animate-pulse rounded-full bg-primary/70' />
                                )}
                              </div>
                              <div className='truncate text-xs text-muted-foreground tabular-nums'>
                                {hasProgress
                                  ? `${progress!.toFixed(0)}%`
                                  : row.task.postProcessDetail}
                              </div>
                            </>
                          )}
                          {errorText && (
                            <div
                              className='line-clamp-2 text-xs leading-relaxed break-words text-destructive'
                              title={errorText}
                            >
                              {errorText}
                            </div>
                          )}
                        </div>
                      </TableCell>
                      <TableCell>
                        <div className='space-y-1 font-mono text-xs'>
                          <div className='flex items-start gap-1.5 text-muted-foreground'>
                            <span className='mt-0.5 shrink-0 rounded bg-muted px-1 font-sans text-xs text-muted-foreground'>
                              入
                            </span>
                            <span className='min-w-0 break-all'>{row.sourceFilePath || '--'}</span>
                          </div>
                          <div className='flex items-start gap-1.5'>
                            <span className='mt-0.5 shrink-0 rounded bg-primary/10 px-1 font-sans text-xs text-primary'>
                              出
                            </span>
                            <span className='min-w-0 break-all'>
                              {row.result?.filePath || row.task.outputFilePath || '--'}
                            </span>
                          </div>
                          <div className='flex items-center gap-1 font-sans text-xs text-muted-foreground'>
                            <ArrowRight className='size-3' />
                            {formatFileSize(row.result?.fileSizeBytes)}
                          </div>
                        </div>
                      </TableCell>
                      <TableCell className='text-xs whitespace-nowrap text-muted-foreground tabular-nums'>
                        {formatDate(row.task.endedAt || row.task.startedAt || row.task.createdAt)}
                      </TableCell>
                      <TableCell className='pe-4 whitespace-nowrap'>
                        <div className='flex items-center justify-end gap-1'>
                          {row.canManualTranscode ? (
                            <Button
                              size='sm'
                              disabled={starting}
                              onClick={() => void startManualTranscode(row.task.id)}
                            >
                              {starting ? (
                                <Loader2 className='size-3.5 animate-spin' />
                              ) : (
                                <Play className='size-3.5' />
                              )}
                              转码
                            </Button>
                          ) : (
                            <Button size='sm' variant='outline' onClick={() => openTask(row.task.id)}>
                              查看
                            </Button>
                          )}
                          <DropdownMenu>
                            <Tooltip>
                              <TooltipTrigger asChild>
                                <DropdownMenuTrigger asChild>
                                  <Button
                                    size='icon-sm'
                                    variant='ghost'
                                    aria-label='更多操作'
                                  >
                                    <MoreHorizontal />
                                  </Button>
                                </DropdownMenuTrigger>
                              </TooltipTrigger>
                              <TooltipContent>更多操作</TooltipContent>
                            </Tooltip>
                            <DropdownMenuContent align='end'>
                              <DropdownMenuItem onClick={() => openTask(row.task.id)}>
                                <FileVideo />
                                查看分片详情
                              </DropdownMenuItem>
                              <DropdownMenuItem onClick={() => openSession(row.task.recordSessionId)}>
                                <Layers />
                                查看会话
                              </DropdownMenuItem>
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

      <ConfirmDialog
        open={resumeConfirmOpen}
        onOpenChange={(open) => !resumingAll && setResumeConfirmOpen(open)}
        title='恢复全部中断转码'
        desc={`确认对当前 ${manualCount} 个可手动转码任务批量发起转码恢复吗？任务将在后台排队执行。`}
        confirmText='开始恢复'
        cancelBtnText='取消'
        isLoading={resumingAll}
        handleConfirm={() => void resumeAllTranscodes()}
        className='sm:max-w-md'
      />
    </Main>
  )
}
