import { useEffect, useState } from 'react'
import { toast } from 'sonner'
import { Info, Loader2 } from 'lucide-react'
import apiClient from '@/api/client'
import { useOperationsStore } from '@/stores/operations-store'
import type { ImportLiveRoomsRequest, ImportLiveRoomsResult, LiveRoom } from '@/types'
import type { OperationJob } from '@/api/operations'
import { platformOptionList } from '@/types'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import { Textarea } from '@/components/ui/textarea'
import { outputFormatOptions, qualityOptions, roomError, roomTitle } from './utils'

function PlatformOverrideSelect({
  value,
  onChange
}: {
  value: string
  onChange: (value: string) => void
}) {
  return (
    <Select value={value} onValueChange={onChange}>
      <SelectTrigger className='w-full'>
        <SelectValue placeholder='自动识别' />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value='auto'>自动识别</SelectItem>
        {platformOptionList.map((option) => (
          <SelectItem key={option.value} value={String(option.value)}>
            {option.label}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}

export function CreateRoomDialog({
  open,
  onOpenChange,
  onCreated,
  onTracked
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  onCreated: () => Promise<void> | void
  onTracked?: () => Promise<void> | void
}) {
  const [url, setUrl] = useState('')
  const [platformOverride, setPlatformOverride] = useState('auto')
  const [loading, setLoading] = useState(false)

  const handleOpenChange = (next: boolean) => {
    if (!next && loading) return
    if (!next) {
      setUrl('')
      setPlatformOverride('auto')
    }
    onOpenChange(next)
  }

  const submit = async (event?: React.FormEvent) => {
    event?.preventDefault()
    const trimmed = url.trim()
    if (!trimmed) {
      toast.warning('请输入直播间链接或房间号')
      return
    }

    setLoading(true)
    try {
      const response = await apiClient.post<LiveRoom | OperationJob>('/live-rooms', {
        url: trimmed,
        platformOverride: platformOverride === 'auto' ? null : Number(platformOverride)
      })
      if (response.status === 202 && 'kind' in response.data) {
        useOperationsStore.getState().track(response.data, (job) => {
          if (job.status === 'succeeded') {
            toast.success('直播间解析完成并已添加')
          } else if (job.status === 'failed') {
            toast.error(job.errorMessage || '短链解析失败，请检查链接后重试')
          }
          void (onTracked ?? onCreated)()
        })
        toast.success('短链已提交后台解析，可在顶部进度栏查看')
      } else {
        toast.success('直播间已添加，正在后台检测状态')
        await onCreated()
      }
      setUrl('')
      setPlatformOverride('auto')
      onOpenChange(false)
    } catch (error) {
      toast.error(roomError(error, '添加直播间失败，请稍后重试'))
    } finally {
      setLoading(false)
    }
  }

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
      <DialogContent className='sm:max-w-[560px]'>
        <DialogHeader>
          <DialogTitle>新增直播间</DialogTitle>
          <DialogDescription>输入直播间链接或房间号，系统将快速入库并在后台自动检测开播状态。</DialogDescription>
        </DialogHeader>
        <form onSubmit={(event) => void submit(event)} className='space-y-4'>
          <div className='space-y-2'>
            <Label htmlFor='create-room-url'>直播间链接 / 房间号</Label>
            <Input
              id='create-room-url'
              value={url}
              onChange={(event) => setUrl(event.target.value)}
              placeholder='粘贴直播间链接或输入房间号'
              autoFocus
            />
          </div>
          <div className='space-y-2'>
            <Label>平台覆盖</Label>
            <PlatformOverrideSelect value={platformOverride} onChange={setPlatformOverride} />
          </div>
          <DialogFooter>
            <Button
              type='button'
              variant='outline'
              disabled={loading}
              onClick={() => handleOpenChange(false)}
            >
              取消
            </Button>
            <Button type='submit' disabled={loading || !url.trim()}>
              {loading && <Loader2 className='animate-spin' />}
              添加直播间
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function ImportRoomsDialog({
  open,
  onOpenChange,
  onTracked
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  onTracked: () => Promise<void> | void
}) {
  const [content, setContent] = useState('')
  const [platformOverride, setPlatformOverride] = useState('auto')
  const [detectRoomMetadata, setDetectRoomMetadata] = useState(true)
  const [detectLiveStatus, setDetectLiveStatus] = useState(true)
  const [loading, setLoading] = useState(false)
  const [submittedJobId, setSubmittedJobId] = useState<string | null>(null)
  const [result, setResult] = useState<ImportLiveRoomsResult | null>(null)

  const handleOpenChange = (next: boolean) => {
    if (!next && loading) return
    if (!next) {
      setContent('')
      setPlatformOverride('auto')
      setDetectRoomMetadata(true)
      setDetectLiveStatus(true)
      setSubmittedJobId(null)
      setResult(null)
    }
    onOpenChange(next)
  }

  const submit = async () => {
    if (loading || submittedJobId) return
    if (!content.trim()) {
      toast.warning('请输入要导入的直播间列表')
      return
    }

    setLoading(true)
    setResult(null)
    try {
      const payload: ImportLiveRoomsRequest = {
        content,
        platformOverride: platformOverride === 'auto' ? null : Number(platformOverride),
        detectRoomMetadata,
        detectLiveStatus
      }
      const { data } = await apiClient.post<OperationJob>('/live-rooms/import', payload)
      setSubmittedJobId(data.id)
      useOperationsStore.getState().track(data, (job) => {
        setSubmittedJobId(null)
        const jobResult = job.result as
          | {
              successCount?: number
              failedCount?: number
              createdCount?: number
              updatedCount?: number
            }
          | undefined
        if (job.status === 'succeeded') {
          const successCount = jobResult?.successCount ?? 0
          const failedCount = jobResult?.failedCount ?? 0
          setResult({
            totalCount: successCount + failedCount,
            successCount,
            failedCount,
            createdCount: jobResult?.createdCount ?? 0,
            updatedCount: jobResult?.updatedCount ?? 0,
            items: []
          })
          const summary = `导入完成：成功 ${successCount} 条，失败 ${failedCount} 条`
          if (failedCount > 0) {
            toast.warning(summary)
          } else {
            toast.success(summary)
          }
        }
        void onTracked()
      })
      toast.success('导入已提交到后台，可在顶部进度栏查看或取消')
    } catch (error) {
      toast.error(roomError(error, '提交导入任务失败，请稍后重试'))
    } finally {
      setLoading(false)
    }
  }

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
      <DialogContent className='flex max-h-[90svh] flex-col gap-0 overflow-hidden p-0 sm:max-w-[720px]'>
        <DialogHeader className='shrink-0 border-b px-6 py-4'>
          <DialogTitle>批量导入直播间</DialogTitle>
          <DialogDescription>每行一条直播间链接，可选附带备注信息。</DialogDescription>
        </DialogHeader>

        <div className='flex-1 space-y-4 overflow-y-auto px-6 py-4'>
          <div className='space-y-2'>
            <Label htmlFor='import-room-content'>直播间列表</Label>
            <Textarea
              id='import-room-content'
              rows={9}
              value={content}
              onChange={(event) => {
                setContent(event.target.value)
                if (submittedJobId) setSubmittedJobId(null)
              }}
              placeholder={
                'https://live.douyin.com/845878323112,主播: 示例\nhttps://www.twitch.tv/example_channel\nhttps://www.youtube.com/watch?v=example12345'
              }
            />
          </div>

          <div className='space-y-2'>
            <Label>平台覆盖</Label>
            <PlatformOverrideSelect value={platformOverride} onChange={setPlatformOverride} />
          </div>

          <div className='grid gap-3 sm:grid-cols-2'>
            <div className='flex items-start justify-between gap-3 rounded-lg border p-3'>
              <div>
                <div className='text-sm font-medium'>检测直播间信息</div>
                <div className='mt-1 text-xs text-muted-foreground'>
                  导入时拉取标题、头像等信息
                </div>
              </div>
              <Switch checked={detectRoomMetadata} onCheckedChange={setDetectRoomMetadata} />
            </div>
            <div className='flex items-start justify-between gap-3 rounded-lg border p-3'>
              <div>
                <div className='text-sm font-medium'>检测开播状态</div>
                <div className='mt-1 text-xs text-muted-foreground'>
                  导入时立即检查是否开播并触发自动录制
                </div>
              </div>
              <Switch checked={detectLiveStatus} onCheckedChange={setDetectLiveStatus} />
            </div>
          </div>

          {result && (
            <Alert variant={result.failedCount > 0 ? 'warning' : 'success'}>
              <Info />
              <AlertTitle>导入结果</AlertTitle>
              <AlertDescription>
                共 {result.totalCount} 条，成功 {result.successCount} 条，新增 {result.createdCount}{' '}
                条，更新 {result.updatedCount} 条，失败 {result.failedCount} 条
              </AlertDescription>
            </Alert>
          )}
        </div>

        <DialogFooter className='shrink-0 border-t px-6 py-3.5'>
          <Button variant='outline' disabled={loading} onClick={() => handleOpenChange(false)}>
            关闭
          </Button>
          <Button
            disabled={loading || Boolean(submittedJobId) || !content.trim()}
            onClick={() => void submit()}
          >
            {loading && <Loader2 className='animate-spin' />}
            {submittedJobId ? '导入中…' : '开始导入'}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

export function StartRecordingDialog({
  open,
  onOpenChange,
  room,
  onStarted
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  room: LiveRoom | null
  onStarted?: () => Promise<void> | void
}) {
  const [preferredQuality, setPreferredQuality] = useState('origin')
  const [outputFormat, setOutputFormat] = useState('0')
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    if (room) {
      setPreferredQuality(room.effectiveSettings.preferredQuality)
      setOutputFormat(String(room.effectiveSettings.outputFormat))
    }
  }, [room])

  const handleOpenChange = (next: boolean) => {
    if (!next && loading) return
    onOpenChange(next)
  }

  const submit = async () => {
    if (!room) return
    setLoading(true)
    try {
      await apiClient.post('/record-tasks/start', {
        liveRoomId: room.id,
        preferredQuality,
        outputFormat: Number(outputFormat)
      })
      toast.success('录制任务已启动')
      onOpenChange(false)
      await onStarted?.()
    } catch (error) {
      toast.error(roomError(error, '启动录制失败，请稍后重试'))
    } finally {
      setLoading(false)
    }
  }

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
      <DialogContent className='sm:max-w-[460px]'>
        <DialogHeader>
          <DialogTitle>启动录制任务</DialogTitle>
          <DialogDescription>{room ? roomTitle(room) : ''}</DialogDescription>
        </DialogHeader>
        <div className='space-y-4'>
          <div className='space-y-2'>
            <Label>画质</Label>
            <Select value={preferredQuality} onValueChange={setPreferredQuality}>
              <SelectTrigger className='w-full'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {qualityOptions.map((option) => (
                  <SelectItem key={option.value} value={option.value}>
                    {option.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <div className='space-y-2'>
            <Label>输出格式</Label>
            <Select value={outputFormat} onValueChange={setOutputFormat}>
              <SelectTrigger className='w-full'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {outputFormatOptions.map((option) => (
                  <SelectItem key={option.value} value={option.value}>
                    {option.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
        </div>
        <DialogFooter>
          <Button variant='outline' disabled={loading} onClick={() => handleOpenChange(false)}>
            取消
          </Button>
          <Button disabled={loading} onClick={() => void submit()}>
            {loading && <Loader2 className='animate-spin' />}
            启动
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
