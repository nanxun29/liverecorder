import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { toast } from 'sonner'
import {
  ArrowUp,
  ChevronDown,
  ChevronRight,
  Download,
  FileText,
  Film,
  FolderOpen,
  Loader2,
  MoreHorizontal,
  RefreshCw,
  Video,
  X
} from 'lucide-react'
import apiClient, { getApiErrorMessage, isRequestCancelled } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { useIsMobile } from '@/hooks/use-mobile'
import { Main } from '@/components/layout/main'
import { MetricChips, PageHeader } from '@/components/page-header'
import { LoadErrorAlert } from '@/components/page-error-alert'
import { SearchInput } from '@/components/search-input'
import { EmptyState } from '@/components/empty-state'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import {
  Dialog,
  DialogContent,
  DialogHeader,
  DialogTitle
} from '@/components/ui/dialog'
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
import { Skeleton } from '@/components/ui/skeleton'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow
} from '@/components/ui/table'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import type { MediaBrowserItem, MediaBrowserResponse, MediaTicket } from '@/types'
import { formatDate, formatFileSize } from '@/lib/format'
import { cn } from '@/lib/utils'

function typeLabel(type: string) {
  switch (type) {
    case 'directory':
      return '目录'
    case 'mp4':
      return 'MP4'
    case 'ts':
      return 'TS'
    case 'xml':
      return 'XML'
    default:
      return '其他'
  }
}

function iconForItem(item: MediaBrowserItem) {
  if (item.type === 'directory') return FolderOpen
  if (item.type === 'mp4') return Video
  if (item.type === 'ts') return Film
  return FileText
}

function iconContainerClass(type: string) {
  if (type === 'directory') return 'bg-primary/10 text-primary'
  if (type === 'mp4') return 'bg-sky-500/10 text-sky-600 dark:text-sky-400'
  if (type === 'ts') return 'bg-amber-500/10 text-amber-600 dark:text-amber-400'
  return 'bg-muted text-muted-foreground'
}

export function MediaBrowserPage() {
  const { submitJob } = useJobSubmission()
  const isMobile = useIsMobile()
  const directoryRequest = useRef<AbortController | null>(null)
  const previewRequest = useRef<AbortController | null>(null)

  const [loading, setLoading] = useState(false)
  const [transcodePath, setTranscodePath] = useState<string | null>(null)
  const [downloadingPaths, setDownloadingPaths] = useState<Set<string>>(() => new Set())
  const [loadError, setLoadError] = useState('')
  const [browser, setBrowser] = useState<MediaBrowserResponse | null>(null)
  const [previewVisible, setPreviewVisible] = useState(false)
  const [previewTitle, setPreviewTitle] = useState('')
  const [previewKind, setPreviewKind] = useState<'video' | 'text' | null>(null)
  const [previewUrl, setPreviewUrl] = useState('')
  const [previewText, setPreviewText] = useState('')
  const [previewLoading, setPreviewLoading] = useState(false)
  const [previewError, setPreviewError] = useState('')
  const [mediaSearch, setMediaSearch] = useState('')
  const [mediaType, setMediaType] = useState('all')
  const [mobileFiltersOpen, setMobileFiltersOpen] = useState(false)

  const directoryCount = browser?.items.filter((item) => item.type === 'directory').length ?? 0
  const mediaFileCount = browser?.items.filter((item) => item.type !== 'directory').length ?? 0
  const transcodeReadyCount = browser?.items.filter((item) => item.canTranscode).length ?? 0

  const filteredItems = useMemo(() => {
    const keyword = mediaSearch.trim().toLowerCase()
    return (browser?.items ?? []).filter((item) => {
      const matchesKeyword =
        !keyword ||
        [item.name, item.relativePath].some((value) => value.toLowerCase().includes(keyword))
      const matchesType =
        mediaType === 'all' ||
        (mediaType === 'directory' && item.type === 'directory') ||
        (mediaType === 'video' && (item.type === 'mp4' || item.type === 'ts')) ||
        (mediaType === 'xml' && item.type === 'xml') ||
        (mediaType === 'other' && !['directory', 'mp4', 'ts', 'xml'].includes(item.type))
      return matchesKeyword && matchesType
    })
  }, [browser, mediaSearch, mediaType])

  const resetPreview = useCallback(() => {
    previewRequest.current?.abort()
    previewRequest.current = null
    setPreviewKind(null)
    setPreviewUrl('')
    setPreviewText('')
    setPreviewLoading(false)
    setPreviewError('')
  }, [])

  const loadDirectory = useCallback(async (path = '', options?: { preserveFilters?: boolean }) => {
    setLoading(true)
    setLoadError('')
    if (!options?.preserveFilters) {
      setMediaSearch('')
      setMediaType('all')
    }
    directoryRequest.current?.abort()
    const controller = new AbortController()
    directoryRequest.current = controller

    try {
      const { data } = await apiClient.get<MediaBrowserResponse>('/media/browser', {
        params: { path },
        signal: controller.signal
      })
      setBrowser(data)
    } catch (error) {
      if (controller.signal.aborted) {
        return
      }
      setLoadError(getApiErrorMessage(error, '录制目录加载失败，请稍后重试。'))
    } finally {
      if (directoryRequest.current === controller) {
        directoryRequest.current = null
        setLoading(false)
      }
    }
  }, [])

  useEffect(() => {
    void loadDirectory()
    return () => {
      directoryRequest.current?.abort()
      resetPreview()
    }
  }, [loadDirectory, resetPreview])

  function clearFilters() {
    setMediaSearch('')
    setMediaType('all')
  }

  function openDirectory(path: string) {
    void loadDirectory(path)
  }

  function refreshCurrentDirectory() {
    void loadDirectory(browser?.currentPath ?? '', { preserveFilters: true })
  }

  async function transcodeFile(item: MediaBrowserItem) {
    setTranscodePath(item.relativePath)
    try {
      await submitJob(
        '/media/transcode-file',
        { relativePath: item.relativePath },
        {
          successMessage: '转码已提交，可在顶部进度栏查看进度或取消',
          onSettled: (job) => {
            if (job.status === 'succeeded') {
              void loadDirectory(browser?.currentPath ?? '', { preserveFilters: true })
            }
          }
        }
      )
    } finally {
      setTranscodePath(null)
    }
  }

  async function previewVideo(item: MediaBrowserItem) {
    resetPreview()
    setPreviewTitle(item.name)
    setPreviewKind('video')
    setPreviewVisible(true)
    setPreviewLoading(true)
    setPreviewError('')

    const controller = new AbortController()
    previewRequest.current = controller

    try {
      const { data } = await apiClient.post<MediaTicket>(
        '/media/ticket',
        { relativePath: item.relativePath, download: false },
        { signal: controller.signal }
      )
      if (controller.signal.aborted) return
      setPreviewUrl(data.url)
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) return
      setPreviewError(getApiErrorMessage(error, '视频预览加载失败，请稍后重试或改为下载查看。'))
    } finally {
      if (previewRequest.current === controller) {
        previewRequest.current = null
        setPreviewLoading(false)
      }
    }
  }

  async function previewTextFile(item: MediaBrowserItem) {
    resetPreview()
    setPreviewTitle(item.name)
    setPreviewKind('text')
    setPreviewVisible(true)
    setPreviewLoading(true)
    setPreviewError('')

    const controller = new AbortController()
    previewRequest.current = controller

    try {
      const { data } = await apiClient.get<string>('/media/file', {
        params: { path: item.relativePath },
        responseType: 'text',
        signal: controller.signal
      })
      if (controller.signal.aborted) return
      setPreviewText(typeof data === 'string' ? data : String(data ?? ''))
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) return
      setPreviewError(getApiErrorMessage(error, '文件预览加载失败，请稍后重试或改为下载查看。'))
    } finally {
      if (previewRequest.current === controller) {
        previewRequest.current = null
        setPreviewLoading(false)
      }
    }
  }

  async function downloadFile(item: MediaBrowserItem) {
    if (downloadingPaths.has(item.relativePath)) return
    setDownloadingPaths((prev) => {
      const next = new Set(prev)
      next.add(item.relativePath)
      return next
    })
    try {
      const { data } = await apiClient.post<MediaTicket>('/media/ticket', {
        relativePath: item.relativePath,
        download: true
      })
      const link = document.createElement('a')
      link.href = data.url
      link.download = item.name
      document.body.appendChild(link)
      link.click()
      link.remove()
    } catch (error) {
      toast.error(getApiErrorMessage(error, '文件下载失败，请稍后重试'))
    } finally {
      setDownloadingPaths((prev) => {
        const next = new Set(prev)
        next.delete(item.relativePath)
        return next
      })
    }
  }

  const breadcrumbs = browser?.breadcrumbs ?? []

  function renderPrimaryAction(row: MediaBrowserItem, isBusy: boolean, canPreview: boolean, className?: string) {
    if (row.type === 'directory') {
      return (
        <Button size='sm' variant='outline' className={className} onClick={() => openDirectory(row.relativePath)}>
          打开
          <ChevronRight />
        </Button>
      )
    }
    if (canPreview) {
      return (
        <Button size='sm' className={className} onClick={() => void previewVideo(row)}>
          预览
        </Button>
      )
    }
    if (row.type === 'xml') {
      return (
        <Button
          size='sm'
          className={className}
          onClick={() => void previewTextFile(row)}
        >
          查看
        </Button>
      )
    }
    return (
      <Button
        size='sm'
        className={className}
        disabled={isBusy}
        onClick={() => void downloadFile(row)}
      >
        {isBusy && <Loader2 className='size-3.5 animate-spin' />}
        下载
      </Button>
    )
  }

  function renderMoreMenu(row: MediaBrowserItem, isBusy: boolean, hasSecondaryDownload: boolean) {
    const isTranscoding = transcodePath === row.relativePath
    return (
      <DropdownMenu>
        <Tooltip>
          <TooltipTrigger asChild>
            <DropdownMenuTrigger asChild>
              <Button size='icon-sm' variant='ghost' aria-label='文件操作'>
                <MoreHorizontal className='size-4' />
              </Button>
            </DropdownMenuTrigger>
          </TooltipTrigger>
          <TooltipContent>更多操作</TooltipContent>
        </Tooltip>
        <DropdownMenuContent align='end'>
          {hasSecondaryDownload && (
            <DropdownMenuItem disabled={isBusy} onClick={() => void downloadFile(row)}>
              {isBusy ? <Loader2 className='size-4 animate-spin' /> : <Download className='size-4' />}
              下载文件
            </DropdownMenuItem>
          )}
          {row.canTranscode && (
            <DropdownMenuItem disabled={isTranscoding} onClick={() => void transcodeFile(row)}>
              {isTranscoding ? <Loader2 className='size-4 animate-spin' /> : <Film className='size-4' />}
              转码为 MP4
            </DropdownMenuItem>
          )}
        </DropdownMenuContent>
      </DropdownMenu>
    )
  }

  const activeMediaFilterCount = mediaType !== 'all' ? 1 : 0

  return (
    <Main className='space-y-4 sm:space-y-6'>
      <PageHeader
        title='录制目录'
        actions={
          <Button
            variant='outline'
            className='size-8 px-0 sm:h-9 sm:w-auto sm:px-3'
            disabled={loading}
            onClick={refreshCurrentDirectory}
          >
            <RefreshCw className={loading ? 'size-4 animate-spin' : 'size-4'} />
            <span className='sr-only sm:not-sr-only'>刷新</span>
          </Button>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={refreshCurrentDirectory}
          retrying={loading}
        />
      )}

      <Card className='gap-0 overflow-hidden py-0'>
        <div className='flex flex-col gap-2 border-b px-3.5 py-2.5 sm:gap-3 sm:px-5 sm:py-4 lg:flex-row lg:items-center lg:justify-between'>
          <div className='flex items-center justify-between gap-2 lg:contents'>
            <nav className='flex min-w-0 flex-wrap items-center gap-1 text-sm' aria-label='目录路径'>
              <FolderOpen className='me-1 size-4 shrink-0 text-muted-foreground' />
              {breadcrumbs.length === 0 && (
                <span className='font-medium text-foreground'>根目录</span>
              )}
              {breadcrumbs.map((breadcrumb, index) => (
                <span key={breadcrumb.relativePath || 'root'} className='flex min-w-0 items-center gap-1'>
                  {index > 0 && <ChevronRight className='size-3.5 shrink-0 text-muted-foreground/60' />}
                  <button
                    type='button'
                    className={
                      index === breadcrumbs.length - 1
                        ? 'max-w-[220px] truncate font-medium text-foreground'
                        : 'max-w-[180px] truncate text-muted-foreground transition-colors hover:text-foreground'
                    }
                    onClick={() => openDirectory(breadcrumb.relativePath)}
                  >
                    {breadcrumb.label}
                  </button>
                </span>
              ))}
            </nav>

            <div className='flex shrink-0 flex-wrap items-center gap-2'>
              <MetricChips
                className='hidden sm:flex'
                items={[
                  { label: '子目录', value: directoryCount },
                  { label: '媒体文件', value: mediaFileCount },
                  { label: '待转码', value: transcodeReadyCount, tone: 'amber' }
                ]}
              />
              {browser?.parentPath !== undefined && browser?.parentPath !== null && (
                <Button
                  variant='outline'
                  className='h-8 px-2.5 sm:h-9 sm:px-3'
                  onClick={() => openDirectory(browser.parentPath || '')}
                >
                  <ArrowUp className='size-4' />
                  <span className='hidden sm:inline'>返回</span>上级
                </Button>
              )}
            </div>
          </div>
        </div>

        <div className='flex flex-col gap-2 border-b px-3 py-2.5 sm:flex-row sm:items-center sm:px-4 sm:py-3'>
          <div className='flex items-center gap-1.5 sm:w-80'>
            <SearchInput
              value={mediaSearch}
              onChange={setMediaSearch}
              placeholder='搜索文件名或相对路径'
              className='min-w-0 flex-1'
            />
            <Button
              type='button'
              variant={mobileFiltersOpen || activeMediaFilterCount > 0 ? 'secondary' : 'outline'}
              className='h-9 shrink-0 gap-1 px-2.5 sm:hidden'
              onClick={() => setMobileFiltersOpen((prev) => !prev)}
              aria-expanded={mobileFiltersOpen}
            >
              筛选
              {activeMediaFilterCount > 0 && (
                <span className='inline-flex size-4 items-center justify-center rounded-full bg-primary text-[11px] font-semibold text-primary-foreground'>
                  {activeMediaFilterCount}
                </span>
              )}
              <ChevronDown
                className={cn('size-3.5 transition-transform', mobileFiltersOpen && 'rotate-180')}
              />
            </Button>
          </div>
          <div
            className={cn(
              'flex flex-wrap items-center gap-2',
              !mobileFiltersOpen && 'hidden sm:flex'
            )}
          >
            <Select value={mediaType} onValueChange={setMediaType}>
              <SelectTrigger className='w-[132px]' aria-label='文件类型筛选'>
                <SelectValue placeholder='全部类型' />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='all'>全部类型</SelectItem>
                <SelectItem value='directory'>目录</SelectItem>
                <SelectItem value='video'>视频</SelectItem>
                <SelectItem value='xml'>XML</SelectItem>
                <SelectItem value='other'>其他</SelectItem>
              </SelectContent>
            </Select>
            {(mediaSearch.trim() !== '' || mediaType !== 'all') && (
              <Button variant='ghost' onClick={clearFilters} className='px-2.5'>
                重置
                <X className='size-3.5' />
              </Button>
            )}
          </div>
          <span
            className={cn(
              'text-xs text-muted-foreground tabular-nums sm:ml-auto',
              !mobileFiltersOpen && 'hidden sm:inline'
            )}
          >
            {filteredItems.length} / {browser?.items.length ?? 0}
          </span>
        </div>

        {loading && !browser ? (
          <div className='space-y-2 p-4'>
            {Array.from({ length: 8 }).map((_, index) => (
              <Skeleton key={index} className='h-12 w-full rounded-lg' />
            ))}
          </div>
        ) : browser && filteredItems.length === 0 ? (
          <div className='p-4'>
            <EmptyState
              title={browser.items.length === 0 ? '目录为空' : '没有匹配的文件'}
              actionText={browser.items.length === 0 ? undefined : '清除筛选'}
              onAction={browser.items.length === 0 ? undefined : clearFilters}
            />
          </div>
        ) : browser && isMobile ? (
          <div className='grid gap-3 p-4' data-testid='media-mobile-cards'>
            {filteredItems.map((row) => {
              const Icon = iconForItem(row)
              const canPreview = row.canPreview ?? row.type === 'mp4'
              const isBusy = downloadingPaths.has(row.relativePath)
              const hasSecondaryDownload = row.type === 'mp4' || row.type === 'xml'
              const hasMenuActions = row.type !== 'directory' && (hasSecondaryDownload || row.canTranscode)

              return (
                <article
                  key={row.relativePath}
                  className='media-card grid min-w-0 gap-3 rounded-xl border bg-card p-3.5'
                >
                  <div className='flex min-w-0 items-start gap-3'>
                    <span
                      className={cn(
                        'flex size-9 shrink-0 items-center justify-center rounded-lg',
                        iconContainerClass(row.type)
                      )}
                    >
                      <Icon className='size-4' />
                    </span>
                    <div className='min-w-0 flex-1'>
                      <div className='break-all text-sm font-medium leading-snug'>{row.name}</div>
                      {row.relativePath !== row.name && (
                        <div className='mt-0.5 truncate font-mono text-xs text-muted-foreground'>
                          {row.relativePath}
                        </div>
                      )}
                      <div className='mt-1.5 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted-foreground tabular-nums'>
                        <span className='rounded-md border bg-background px-1.5 py-0.5 text-[11px] font-medium'>
                          {typeLabel(row.type)}
                        </span>
                        {row.type !== 'directory' && <span>{formatFileSize(row.sizeBytes)}</span>}
                        <span>{formatDate(row.modifiedAt)}</span>
                      </div>
                    </div>
                  </div>
                  <div className='flex items-center gap-2 border-t pt-2.5'>
                    {renderPrimaryAction(row, isBusy, canPreview, 'flex-1')}
                    {hasMenuActions && renderMoreMenu(row, isBusy, hasSecondaryDownload)}
                  </div>
                </article>
              )
            })}
          </div>
        ) : browser ? (
          <div className='overflow-x-auto' data-testid='media-table-scroll'>
            <Table>
              <TableHeader>
                <TableRow className='bg-muted/30 hover:bg-muted/30'>
                  <TableHead className='min-w-[280px] ps-4'>名称</TableHead>
                  <TableHead className='w-[90px]'>类型</TableHead>
                  <TableHead className='w-[110px]'>大小</TableHead>
                  <TableHead className='w-[170px]'>修改时间</TableHead>
                  <TableHead className='w-[130px] pe-4 text-right'>操作</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {filteredItems.map((row) => {
                  const Icon = iconForItem(row)
                  const canPreview = row.canPreview ?? row.type === 'mp4'
                  const isBusy = downloadingPaths.has(row.relativePath)
                  const hasSecondaryDownload = row.type === 'mp4' || row.type === 'xml'
                  const hasMenuActions = row.type !== 'directory' && (hasSecondaryDownload || row.canTranscode)

                  return (
                    <TableRow key={row.relativePath} className='group'>
                      <TableCell className='ps-4'>
                        <div className='flex items-center gap-3'>
                          <span
                            className={`flex size-9 shrink-0 items-center justify-center rounded-lg ${iconContainerClass(row.type)}`}
                          >
                            <Icon className='size-4' />
                          </span>
                          <div className='min-w-0'>
                            <div className='truncate text-sm font-medium'>{row.name}</div>
                            {row.relativePath !== row.name && (
                              <div className='mt-0.5 truncate font-mono text-xs text-muted-foreground'>
                                {row.relativePath}
                              </div>
                            )}
                          </div>
                        </div>
                      </TableCell>
                      <TableCell>
                        <span className='rounded-md border bg-background px-1.5 py-0.5 text-xs font-medium text-muted-foreground'>
                          {typeLabel(row.type)}
                        </span>
                      </TableCell>
                      <TableCell className='text-xs text-muted-foreground tabular-nums'>
                        {row.type === 'directory' ? '--' : formatFileSize(row.sizeBytes)}
                      </TableCell>
                      <TableCell className='text-xs whitespace-nowrap text-muted-foreground tabular-nums'>
                        {formatDate(row.modifiedAt)}
                      </TableCell>
                      <TableCell className='pe-4'>
                        <div className='flex items-center justify-end gap-1'>
                          {renderPrimaryAction(row, isBusy, canPreview)}
                          {hasMenuActions && renderMoreMenu(row, isBusy, hasSecondaryDownload)}
                        </div>
                      </TableCell>
                    </TableRow>
                  )
                })}
              </TableBody>
            </Table>
          </div>
        ) : null}
      </Card>

      <Dialog
        open={previewVisible}
        onOpenChange={(open) => {
          setPreviewVisible(open)
          if (!open) {
            resetPreview()
          }
        }}
      >
        <DialogContent className='w-[min(980px,92vw)] sm:max-w-[980px]'>
          <DialogHeader>
            <DialogTitle className='break-all'>{previewTitle}</DialogTitle>
          </DialogHeader>
          {previewLoading ? (
            <div className='grid aspect-video min-h-[240px] place-items-center rounded-lg border border-dashed bg-muted/30 text-sm text-muted-foreground'>
              <span className='inline-flex items-center gap-2'>
                <Loader2 className='size-4 animate-spin' />
                {previewKind === 'video' ? '正在加载视频…' : '正在加载文件…'}
              </span>
            </div>
          ) : previewError ? (
            <div className='grid aspect-video min-h-[240px] place-items-center rounded-lg border border-dashed bg-muted/30 px-6 text-center text-sm text-destructive'>
              {previewError}
            </div>
          ) : previewKind === 'video' && previewUrl ? (
            <video
              className='max-h-[72vh] w-full rounded-lg bg-black'
              src={previewUrl}
              controls
              preload='metadata'
            />
          ) : previewKind === 'text' ? (
            <pre className='max-h-[72vh] w-full overflow-auto rounded-lg border bg-muted/30 p-4 font-mono text-xs leading-relaxed whitespace-pre-wrap break-all'>
              {previewText || '文件内容为空'}
            </pre>
          ) : null}
        </DialogContent>
      </Dialog>
    </Main>
  )
}
