import { useEffect, useState } from 'react'
import { toast } from 'sonner'
import { Loader2 } from 'lucide-react'
import apiClient from '@/api/client'
import type { LiveRoom } from '@/types'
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
import {
  booleanOverrideOptions,
  inheritValue,
  nullableBooleanToInput,
  nullableNumberFromSelect,
  nullableNumberToInput,
  nullableString,
  nullableStringFromSelect,
  outputFormatOptions,
  parseNullableBoolean,
  parseNullableInt,
  qualityOptions,
  recordingTemplateOptions,
  roomError,
  roomTitle,
  saveModeOptions
} from './utils'

interface SettingsFormState {
  remark: string
  alias: string
  pollingIntervalSecondsOverride: string
  isPinned: boolean
  isPriority: boolean
  preferredQualityOverride: string
  outputFormatOverride: string
  saveModeOverride: string
  recordingTemplateOverride: string
  segmentDurationMinutesOverride: string
  enableAutoReconnectOverride: string
  reconnectDelayMaxSecondsOverride: string
  readWriteTimeoutMillisecondsOverride: string
  enableDanmakuRecordingOverride: string
  danmakuIncludeNonChatEventsOverride: string
  danmakuMinPollIntervalMillisecondsOverride: string
  danmakuRetryDelayMaxSecondsOverride: string
}

function buildFormState(room: LiveRoom): SettingsFormState {
  return {
    remark: room.remark ?? '',
    alias: room.alias ?? '',
    pollingIntervalSecondsOverride: nullableNumberToInput(room.pollingIntervalSecondsOverride),
    isPinned: room.isPinned,
    isPriority: room.isPriority,
    preferredQualityOverride: room.overrides.preferredQuality ?? inheritValue,
    outputFormatOverride: room.overrides.outputFormat != null ? String(room.overrides.outputFormat) : inheritValue,
    saveModeOverride: room.overrides.saveMode != null ? String(room.overrides.saveMode) : inheritValue,
    recordingTemplateOverride:
      room.overrides.recordingTemplate != null ? String(room.overrides.recordingTemplate) : inheritValue,
    segmentDurationMinutesOverride: nullableNumberToInput(room.overrides.segmentDurationMinutes),
    enableAutoReconnectOverride: nullableBooleanToInput(room.overrides.enableAutoReconnect),
    reconnectDelayMaxSecondsOverride: nullableNumberToInput(room.overrides.reconnectDelayMaxSeconds),
    readWriteTimeoutMillisecondsOverride: nullableNumberToInput(room.overrides.readWriteTimeoutMilliseconds),
    enableDanmakuRecordingOverride: nullableBooleanToInput(room.overrides.enableDanmakuRecording),
    danmakuIncludeNonChatEventsOverride: nullableBooleanToInput(room.overrides.danmakuIncludeNonChatEvents),
    danmakuMinPollIntervalMillisecondsOverride: nullableNumberToInput(
      room.overrides.danmakuMinPollIntervalMilliseconds
    ),
    danmakuRetryDelayMaxSecondsOverride: nullableNumberToInput(room.overrides.danmakuRetryDelayMaxSeconds)
  }
}

function OverrideSelect({
  value,
  onChange,
  options
}: {
  value: string
  onChange: (value: string) => void
  options: readonly { value: string; label: string }[]
}) {
  return (
    <Select value={value} onValueChange={onChange}>
      <SelectTrigger className='w-full'>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value={inheritValue}>跟随全局</SelectItem>
        {options.map((option) => (
          <SelectItem key={option.value} value={option.value}>
            {option.label}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}

export function RoomSettingsDialog({
  open,
  onOpenChange,
  room,
  onSaved
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  room: LiveRoom | null
  onSaved: (room: LiveRoom) => void
}) {
  const [form, setForm] = useState<SettingsFormState | null>(null)
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    if (open && room) {
      setForm(buildFormState(room))
    }
  }, [open, room])

  const update = <K extends keyof SettingsFormState>(key: K, value: SettingsFormState[K]) => {
    setForm((prev) => (prev ? { ...prev, [key]: value } : prev))
  }

  const save = async () => {
    if (!room || !form) return
    setLoading(true)
    try {
      await apiClient.put<LiveRoom>(`/live-rooms/${room.id}/metadata`, {
        remark: nullableString(form.remark),
        isPinned: form.isPinned,
        alias: nullableString(form.alias),
        isPriority: form.isPriority,
        pollingIntervalSecondsOverride: parseNullableInt(form.pollingIntervalSecondsOverride)
      })

      const { data } = await apiClient.put<LiveRoom>(`/live-rooms/${room.id}/settings`, {
        preferredQualityOverride: nullableStringFromSelect(form.preferredQualityOverride),
        outputFormatOverride: nullableNumberFromSelect(form.outputFormatOverride),
        saveModeOverride: nullableNumberFromSelect(form.saveModeOverride),
        recordingTemplateOverride: nullableNumberFromSelect(form.recordingTemplateOverride),
        segmentDurationMinutesOverride: parseNullableInt(form.segmentDurationMinutesOverride),
        enableAutoReconnectOverride: parseNullableBoolean(form.enableAutoReconnectOverride),
        reconnectDelayMaxSecondsOverride: parseNullableInt(form.reconnectDelayMaxSecondsOverride),
        readWriteTimeoutMillisecondsOverride: parseNullableInt(form.readWriteTimeoutMillisecondsOverride),
        enableDanmakuRecordingOverride: parseNullableBoolean(form.enableDanmakuRecordingOverride),
        danmakuIncludeNonChatEventsOverride: parseNullableBoolean(form.danmakuIncludeNonChatEventsOverride),
        danmakuMinPollIntervalMillisecondsOverride: parseNullableInt(
          form.danmakuMinPollIntervalMillisecondsOverride
        ),
        danmakuRetryDelayMaxSecondsOverride: parseNullableInt(form.danmakuRetryDelayMaxSecondsOverride)
      })

      onSaved(data)
      toast.success('直播间配置已保存。')
      onOpenChange(false)
    } catch (error) {
      toast.error(roomError(error, '保存直播间配置失败，请稍后重试。'))
    } finally {
      setLoading(false)
    }
  }

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className='max-h-[90svh] overflow-y-auto sm:max-w-[840px]'>
        <DialogHeader>
          <DialogTitle>直播间录制配置</DialogTitle>
          <DialogDescription>当前直播间：{room ? roomTitle(room) : '-'}</DialogDescription>
        </DialogHeader>

        {form && (
          <div className='space-y-5'>
            <div className='grid gap-4 sm:grid-cols-2'>
              <div className='space-y-2'>
                <Label htmlFor='room-remark'>备注</Label>
                <Input
                  id='room-remark'
                  value={form.remark}
                  onChange={(event) => update('remark', event.target.value)}
                />
              </div>
              <div className='space-y-2'>
                <Label htmlFor='room-alias'>主播别名</Label>
                <Input
                  id='room-alias'
                  value={form.alias}
                  onChange={(event) => update('alias', event.target.value)}
                />
              </div>
              <div className='space-y-2'>
                <Label htmlFor='room-polling'>单房间检测间隔（秒）</Label>
                <Input
                  id='room-polling'
                  value={form.pollingIntervalSecondsOverride}
                  onChange={(event) => update('pollingIntervalSecondsOverride', event.target.value)}
                />
              </div>
              <div className='flex items-end gap-6 pb-2'>
                <label className='flex items-center gap-2 text-sm'>
                  <Switch
                    checked={form.isPinned}
                    onCheckedChange={(checked) => update('isPinned', checked)}
                  />
                  置顶常用直播间
                </label>
                <label className='flex items-center gap-2 text-sm'>
                  <Switch
                    checked={form.isPriority}
                    onCheckedChange={(checked) => update('isPriority', checked)}
                  />
                  重点主播
                </label>
              </div>
            </div>

            <div className='border-t pt-4'>
              <h4 className='mb-3 text-sm font-semibold'>录制覆盖</h4>
              <p className='mb-3 text-xs text-muted-foreground'>
                留空或选择“跟随全局”时使用全局配置。
              </p>
              <div className='grid gap-4 sm:grid-cols-2'>
                <div className='space-y-2'>
                  <Label>默认画质</Label>
                  <OverrideSelect
                    value={form.preferredQualityOverride}
                    onChange={(value) => update('preferredQualityOverride', value)}
                    options={qualityOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>默认输出格式</Label>
                  <OverrideSelect
                    value={form.outputFormatOverride}
                    onChange={(value) => update('outputFormatOverride', value)}
                    options={outputFormatOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>保存模式</Label>
                  <OverrideSelect
                    value={form.saveModeOverride}
                    onChange={(value) => update('saveModeOverride', value)}
                    options={saveModeOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>录制模板</Label>
                  <OverrideSelect
                    value={form.recordingTemplateOverride}
                    onChange={(value) => update('recordingTemplateOverride', value)}
                    options={recordingTemplateOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label htmlFor='room-segment-duration'>分段时长（分钟）</Label>
                  <Input
                    id='room-segment-duration'
                    value={form.segmentDurationMinutesOverride}
                    onChange={(event) => update('segmentDurationMinutesOverride', event.target.value)}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>自动重连</Label>
                  <OverrideSelect
                    value={form.enableAutoReconnectOverride}
                    onChange={(value) => update('enableAutoReconnectOverride', value)}
                    options={booleanOverrideOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label htmlFor='room-reconnect-delay'>最大重连延迟（秒）</Label>
                  <Input
                    id='room-reconnect-delay'
                    value={form.reconnectDelayMaxSecondsOverride}
                    onChange={(event) => update('reconnectDelayMaxSecondsOverride', event.target.value)}
                  />
                </div>
                <div className='space-y-2'>
                  <Label htmlFor='room-rw-timeout'>读写超时（毫秒）</Label>
                  <Input
                    id='room-rw-timeout'
                    value={form.readWriteTimeoutMillisecondsOverride}
                    onChange={(event) => update('readWriteTimeoutMillisecondsOverride', event.target.value)}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>启用弹幕录制</Label>
                  <OverrideSelect
                    value={form.enableDanmakuRecordingOverride}
                    onChange={(value) => update('enableDanmakuRecordingOverride', value)}
                    options={booleanOverrideOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>记录非聊天事件</Label>
                  <OverrideSelect
                    value={form.danmakuIncludeNonChatEventsOverride}
                    onChange={(value) => update('danmakuIncludeNonChatEventsOverride', value)}
                    options={booleanOverrideOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label htmlFor='room-danmaku-poll'>弹幕最小轮询间隔（毫秒）</Label>
                  <Input
                    id='room-danmaku-poll'
                    value={form.danmakuMinPollIntervalMillisecondsOverride}
                    onChange={(event) =>
                      update('danmakuMinPollIntervalMillisecondsOverride', event.target.value)
                    }
                  />
                </div>
                <div className='space-y-2'>
                  <Label htmlFor='room-danmaku-retry'>弹幕最大重试退避（秒）</Label>
                  <Input
                    id='room-danmaku-retry'
                    value={form.danmakuRetryDelayMaxSecondsOverride}
                    onChange={(event) => update('danmakuRetryDelayMaxSecondsOverride', event.target.value)}
                  />
                </div>
              </div>
            </div>
          </div>
        )}

        <DialogFooter>
          <Button variant='outline' disabled={loading} onClick={() => onOpenChange(false)}>
            取消
          </Button>
          <Button disabled={loading || !form} onClick={() => void save()}>
            {loading && <Loader2 className='animate-spin' />}
            保存配置
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
