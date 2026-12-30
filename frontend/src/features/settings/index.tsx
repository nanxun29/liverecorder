import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import {
  AlertCircle,
  AlertTriangle,
  Bell,
  ChevronDown,
  Clapperboard,
  CloudUpload,
  Download,
  FolderOpen,
  FolderTree,
  Globe,
  HardDrive,
  Key,
  KeyRound,
  Loader2,
  Mail,
  MessageSquare,
  Play,
  Plug,
  Plus,
  RefreshCw,
  Save,
  Send,
  ShieldCheck,
  SlidersHorizontal,
  Terminal,
  Trash2,
  Upload,
  Webhook,
  X
} from 'lucide-react'
import apiClient, { getApiErrorMessage, isRequestCancelled } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { useAuthStore } from '@/stores/auth-store'
import { useOperationsStore } from '@/stores/operations-store'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/page-header'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { HintTooltip, LoadErrorAlert } from '@/components/page-error-alert'
import { PasswordInput } from '@/components/password-input'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Collapsible,
  CollapsibleContent,
  CollapsibleTrigger
} from '@/components/ui/collapsible'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { Switch } from '@/components/ui/switch'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Textarea } from '@/components/ui/textarea'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { cn } from '@/lib/utils'
import type {
  CleanupOperation,
  EventScriptTestResult,
  OAuthSettings,
  OAuthTestResult,
  OpenListConnectionTestResult,
  OpenListDirectoryItem,
  OpenListDirectoryListResult,
  PlatformRequestSettings,
  SystemSettings,
  WebhookTestResult
} from '@/types'
import {
  createDefaultPlatformRequestSettingsMap,
  outputFormatLabelMap,
  platformOptionList,
  qualityOptionList,
  recordingTemplateLabelMap,
  saveModeLabelMap,
  taskStatusLabelMap
} from '@/types'
import {
  EMAIL_TEMPLATE_TOKEN_GROUPS,
  EVENT_SCRIPT_MODE_OPTIONS,
  OUTPUT_TEMPLATE_TOKENS,
  RETENTION_VIDEO_FILE_OPTIONS,
  SETTING_SECTIONS,
  UPLOAD_TARGET_OPTIONS,
  WEBHOOK_TEMPLATE_TOKEN_GROUPS,
  createDefaultSettingsForm,
  createDefaultSsoSettings,
  normalizeSettingSection,
  type ScriptEventType,
  type SettingSection,
  type SettingsFormModel
} from './defaults'
import { Field, SwitchField, TestResultBox, TokenChipGroups, TokenChips } from './fields'
import { ApiKeysSection } from './api-keys-section'

const RETENTION_CLEANUP_STATUS_LABELS: Record<CleanupOperation['status'], string> = {
  queued: '等待执行',
  running: '执行中',
  completed: '已完成',
  failed: '失败',
  cancelled: '已取消'
}

const RETENTION_TASK_STATUS_OPTIONS = Object.entries(taskStatusLabelMap)
  .map(([value, label]) => ({ value: Number(value), label }))
  .filter((option) => ![1, 2, 3].includes(option.value))


const SETTINGS_SYSTEM_NAV_ITEMS = [
  { value: 'recording', label: '录制与巡检', icon: Clapperboard },
  { value: 'upload', label: '上传与归档', icon: CloudUpload },
  { value: 'automation', label: '自动化脚本', icon: Terminal },
  { value: 'notifications', label: '通知', icon: Bell },
  { value: 'platform', label: '平台请求', icon: Globe }
] as const

const SETTINGS_AUTH_NAV_ITEMS = [
  { value: 'account', label: '账号安全', icon: ShieldCheck },
  { value: 'sso', label: '单点登录', icon: KeyRound },
  { value: 'api-keys', label: 'API 密钥', icon: Key }
] as const

function normalizePlatformRequestSettings(
  value?: Record<string, PlatformRequestSettings> | null
): Record<string, PlatformRequestSettings> {
  const defaults = createDefaultPlatformRequestSettingsMap()

  if (!value) {
    return defaults
  }

  for (const platform of platformOptionList) {
    const current = value[platform.key]
    if (!current) {
      continue
    }

    defaults[platform.key] = {
      proxy: {
        enabled: current.proxy?.enabled ?? defaults[platform.key].proxy.enabled,
        proxyUrl: current.proxy?.proxyUrl ?? defaults[platform.key].proxy.proxyUrl
      },
      userAgent: current.userAgent ?? defaults[platform.key].userAgent,
      referer: current.referer ?? defaults[platform.key].referer,
      cookie: current.cookie ?? defaults[platform.key].cookie
    }
  }

  return defaults
}

function normalizeOpenListPath(path: string) {
  const segments = path.replace(/\\/g, '/').split('/').filter(Boolean)
  return segments.length === 0 ? '/' : `/${segments.join('/')}`
}

function parseDownloadFileName(contentDisposition?: string) {
  if (!contentDisposition) {
    return null
  }

  const utf8Match = contentDisposition.match(/filename\*=UTF-8''([^;]+)/i)
  if (utf8Match?.[1]) {
    return decodeURIComponent(utf8Match[1])
  }

  const plainMatch = contentDisposition.match(/filename="?([^"]+)"?/i)
  return plainMatch?.[1] ?? null
}

function NumberInput({
  value,
  onChange,
  min,
  max,
  step,
  disabled,
  id,
  className
}: {
  value: number
  onChange: (value: number) => void
  min?: number
  max?: number
  step?: number
  disabled?: boolean
  id?: string
  className?: string
}) {
  const [draft, setDraft] = useState(() => (Number.isFinite(value) ? String(value) : ''))

  useEffect(() => {
    const parsedDraft = draft.trim() === '' ? NaN : Number(draft)
    if (parsedDraft !== value) {
      setDraft(Number.isFinite(value) ? String(value) : '')
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [value])

  return (
    <Input
      id={id}
      type='number'
      value={draft}
      min={min}
      max={max}
      step={step}
      disabled={disabled}
      className={className}
      onChange={(event) => {
        const raw = event.target.value
        setDraft(raw)
        if (raw.trim() === '') return
        const next = Number(raw)
        if (Number.isFinite(next)) {
          onChange(next)
        }
      }}
      onBlur={() => {
        if (draft.trim() === '' || !Number.isFinite(Number(draft))) {
          setDraft(Number.isFinite(value) ? String(value) : '')
          return
        }
        let next = Number(draft)
        if (min !== undefined && next < min) next = min
        if (max !== undefined && next > max) next = max
        setDraft(String(next))
        if (next !== value) {
          onChange(next)
        }
      }}
    />
  )
}

export function SettingsPage({ section }: { section?: string }) {
  const navigate = useNavigate()
  const { submitJob } = useJobSubmission()
  const activeSection = normalizeSettingSection(section)

  const [loading, setLoading] = useState(false)
  const [loadedOnce, setLoadedOnce] = useState(false)
  const [saving, setSaving] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [showAdvancedSettings, setShowAdvancedSettings] = useState(false)
  const [notificationChannel, setNotificationChannel] = useState<'webhook' | 'email'>('webhook')
  const [selectedPlatformKey, setSelectedPlatformKey] = useState(platformOptionList[0]?.key ?? 'douyin')
  const [form, setForm] = useState<SettingsFormModel>(createDefaultSettingsForm)
  const [savedSnapshot, setSavedSnapshot] = useState<string | null>(null)
  const [exportingSettings, setExportingSettings] = useState(false)
  const [importingSettings, setImportingSettings] = useState(false)
  const [runningRetentionCleanup, setRunningRetentionCleanup] = useState(false)
  const [retentionCleanupConfirmOpen, setRetentionCleanupConfirmOpen] = useState(false)
  const [retentionCleanupOperation, setRetentionCleanupOperation] =
    useState<CleanupOperation | null>(null)
  const [pendingDiscard, setPendingDiscard] = useState(false)

  // SSO
  const [ssoSettings, setSsoSettings] = useState<OAuthSettings>(createDefaultSsoSettings)
  const [savedSsoSnapshot, setSavedSsoSnapshot] = useState<string | null>(null)
  const [ssoNewGroup, setSsoNewGroup] = useState('')
  const [ssoLoading, setSsoLoading] = useState(false)
  const [ssoSaving, setSsoSaving] = useState(false)
  const [ssoTesting, setSsoTesting] = useState(false)
  const [ssoError, setSsoError] = useState('')
  const [ssoTestResult, setSsoTestResult] = useState<OAuthTestResult | null>(null)

  // OpenList
  const [testingOpenList, setTestingOpenList] = useState(false)
  const [openListTestResult, setOpenListTestResult] =
    useState<OpenListConnectionTestResult | null>(null)
  const [openListDirectoryLoading, setOpenListDirectoryLoading] = useState(false)
  const [openListDirectoryDialogVisible, setOpenListDirectoryDialogVisible] = useState(false)
  const [openListDirectoryPickerTarget, setOpenListDirectoryPickerTarget] = useState<
    'source' | 'destination'
  >('source')
  const [openListCurrentDirectory, setOpenListCurrentDirectory] = useState('/')
  const [openListCurrentDirectoryCanWrite, setOpenListCurrentDirectoryCanWrite] = useState(false)
  const [openListDirectories, setOpenListDirectories] = useState<OpenListDirectoryItem[]>([])

  // Notifications
  const [testingEmail, setTestingEmail] = useState(false)
  const [testingWebhook, setTestingWebhook] = useState(false)
  const [webhookTestResult, setWebhookTestResult] = useState<WebhookTestResult | null>(null)
  const [emailTemplatesOpen, setEmailTemplatesOpen] = useState(false)

  // Event scripts
  const [scriptTesting, setScriptTesting] = useState<Record<ScriptEventType, boolean>>({
    live_started: false,
    live_ended: false,
    segment_completed: false
  })
  const [scriptTestResults, setScriptTestResults] = useState<
    Record<ScriptEventType, EventScriptTestResult | null>
  >({
    live_started: null,
    live_ended: null,
    segment_completed: null
  })

  // Password
  const [pwdForm, setPwdForm] = useState({
    currentPassword: '',
    newPassword: '',
    confirmPassword: ''
  })
  const [pwdError, setPwdError] = useState('')
  const [changingPassword, setChangingPassword] = useState(false)

  const settingsImportInput = useRef<HTMLInputElement | null>(null)
  const mountedRef = useRef(true)
  const emailTestAbortRef = useRef<AbortController | null>(null)
  const webhookTestAbortRef = useRef<AbortController | null>(null)
  const ssoTestAbortRef = useRef<AbortController | null>(null)
  const openListTestAbortRef = useRef<AbortController | null>(null)
  const openListDirAbortRef = useRef<AbortController | null>(null)

  const savedFormObj = useMemo<SettingsFormModel | null>(() => {
    if (!savedSnapshot) return null
    try {
      return JSON.parse(savedSnapshot) as SettingsFormModel
    } catch {
      return null
    }
  }, [savedSnapshot])

  const systemDirty =
    savedSnapshot !== null && !loading && JSON.stringify(form) !== savedSnapshot
  const ssoDirty =
    savedSsoSnapshot !== null && !ssoLoading && JSON.stringify(ssoSettings) !== savedSsoSnapshot
  const isDirty = systemDirty || ssoDirty
  const isSavingAny = saving || ssoSaving

  const dirtySectionSet = useMemo(() => {
    const dirty = new Set<SettingSection>()
    if (savedFormObj && systemDirty) {
      const same = (keys: (keyof SettingsFormModel)[]) =>
        keys.every((k) => JSON.stringify(form[k]) === JSON.stringify(savedFormObj[k]))
      if (
        !same([
          'ffmpegPath',
          'outputRoot',
          'outputDirectoryTemplate',
          'outputFileNameTemplate',
          'defaultQuality',
          'defaultOutputFormat',
          'saveMode',
          'recordingTemplate',
          'segmentDurationMinutes',
          'maxConcurrentFfmpegTranscodeTasks',
          'mp4FinalizeTimeoutMinutes',
          'enableStorageGuard',
          'pauseRecordingWhenFreeSpaceBelowMegabytes',
          'resumeRecordingWhenFreeSpaceAboveMegabytes',
          'storageGreenThresholdPercent',
          'storageRedThresholdPercent',
          'enableRetentionCleanup',
          'retentionDays',
          'retentionDeleteFiles',
          'retentionRequireUploadSuccess',
          'retentionVideoFileCondition',
          'retentionTaskStatuses',
          'enableAutoReconnect',
          'reconnectDelayMaxSeconds',
          'readWriteTimeoutMilliseconds',
          'enableDanmakuRecording',
          'danmakuIncludeNonChatEvents',
          'danmakuMinPollIntervalMilliseconds',
          'danmakuRetryDelayMaxSeconds',
          'enableBackgroundPolling',
          'autoStartRecordingOnLive',
          'pollingIntervalSeconds',
          'useAliasForStorage'
        ])
      ) {
        dirty.add('recording')
      }
      if (
        !same([
          'enableFileUpload',
          'enableAutoUpload',
          'deleteLocalFilesAfterUpload',
          'uploadTarget',
          'webDavUpload',
          's3Upload',
          'openListUpload'
        ])
      ) {
        dirty.add('upload')
      }
      if (
        !same([
          'enableEventScripts',
          'enableLiveStartedScript',
          'liveStartedScriptMode',
          'liveStartedScriptPath',
          'liveStartedScriptContent',
          'enableLiveEndedScript',
          'liveEndedScriptMode',
          'liveEndedScriptPath',
          'liveEndedScriptContent',
          'enableSegmentCompletedScript',
          'segmentCompletedScriptMode',
          'segmentCompletedScriptPath',
          'segmentCompletedScriptContent',
          'eventScriptTimeoutSeconds',
          'eventScriptRetryAttempts',
          'eventScriptRetryDelaySeconds'
        ])
      ) {
        dirty.add('automation')
      }
      if (
        !same([
          'enableWebhookNotification',
          'notifyWebhookOnLiveStarted',
          'notifyWebhookOnException',
          'webhookUrl',
          'webhookHeaders',
          'webhookBodyTemplate',
          'webhookTimeoutSeconds',
          'enableEmailNotification',
          'emailUseSsl',
          'notifyOnLiveStarted',
          'notifyOnException',
          'emailSmtpHost',
          'emailSmtpPort',
          'emailFromDisplayName',
          'emailUsername',
          'emailPassword',
          'emailFromAddress',
          'emailToAddresses',
          'emailLiveStartedSubjectTemplate',
          'emailLiveStartedBodyTemplateHtml',
          'emailExceptionSubjectTemplate',
          'emailExceptionBodyTemplateHtml'
        ])
      ) {
        dirty.add('notifications')
      }
      if (
        !same([
          'platformRequestSettings',
          'douyinProxy',
          'bilibiliProxy',
          'huyaProxy',
          'douyinUserAgent',
          'douyinReferer',
          'douyinCookie'
        ])
      ) {
        dirty.add('platform')
      }
    }
    if (ssoDirty) {
      dirty.add('sso')
    }
    return dirty
  }, [form, savedFormObj, systemDirty, ssoDirty])

  const retentionCleanupFinished =
    retentionCleanupOperation?.status === 'completed' ||
    retentionCleanupOperation?.status === 'failed' ||
    retentionCleanupOperation?.status === 'cancelled'
  const retentionCleanupWarningsPreview = retentionCleanupOperation?.warnings.slice(0, 6) ?? []
  const retentionCleanupProgressText = retentionCleanupOperation
    ? retentionCleanupOperation.totalSessionCount === 0
      ? retentionCleanupOperation.status === 'queued'
        ? '正在扫描候选录制会话'
        : '0 / 0'
      : `${retentionCleanupOperation.processedSessionCount} / ${retentionCleanupOperation.totalSessionCount}`
    : ''
  const retentionCleanupSummary = retentionCleanupOperation
    ? [
        `会话 ${retentionCleanupOperation.deletedSessionCount}`,
        `分片 ${retentionCleanupOperation.deletedTaskCount}`,
        `结果 ${retentionCleanupOperation.deletedResultCount}`,
        `日志 ${retentionCleanupOperation.deletedLogCount}`,
        `视频 ${retentionCleanupOperation.deletedFileCount}`,
        `弹幕 ${retentionCleanupOperation.deletedDanmakuFileCount}`
      ].join(' · ')
    : ''

  const canSendTestEmail = Boolean(
    form.emailSmtpHost.trim() && form.emailFromAddress.trim() && form.emailToAddresses.trim()
  )
  const canSendTestWebhook = Boolean(form.webhookUrl.trim())

  const openListPickerTitle =
    openListDirectoryPickerTarget === 'source'
      ? '选择 OpenList 源挂载根目录'
      : '选择 OpenList 目标归档根目录'

  const openListParentDirectory = useMemo(() => {
    const normalized = normalizeOpenListPath(openListCurrentDirectory)
    if (normalized === '/') {
      return '/'
    }
    const index = normalized.lastIndexOf('/')
    return index <= 0 ? '/' : normalized.slice(0, index)
  }, [openListCurrentDirectory])

  const updateForm = useCallback((patch: Partial<SettingsFormModel>) => {
    setForm((prev) => ({ ...prev, ...patch }))
  }, [])

  const applyLoadedSettings = useCallback((data: SystemSettings) => {
    const next: SettingsFormModel = {
      ...createDefaultSettingsForm(),
      ...data
    }
    next.platformRequestSettings = normalizePlatformRequestSettings(data.platformRequestSettings)
    const defaults = createDefaultSettingsForm()
    next.douyinProxy = { ...(data.platformRequestSettings?.douyin?.proxy ?? defaults.douyinProxy) }
    next.bilibiliProxy = {
      ...(data.platformRequestSettings?.bilibili?.proxy ?? defaults.bilibiliProxy)
    }
    next.huyaProxy = { ...(data.platformRequestSettings?.huya?.proxy ?? defaults.huyaProxy) }
    next.douyinUserAgent = data.platformRequestSettings?.douyin?.userAgent ?? ''
    next.douyinReferer =
      data.platformRequestSettings?.douyin?.referer ?? defaults.douyinReferer
    next.douyinCookie = data.platformRequestSettings?.douyin?.cookie ?? ''
    setForm(next)
    setSavedSnapshot(JSON.stringify(next))
  }, [])

  const loadSettings = useCallback(async () => {
    setLoading(true)
    setLoadError('')

    try {
      const { data } = await apiClient.get<SystemSettings>('/settings')
      applyLoadedSettings(data)
      setLoadedOnce(true)
    } catch (error) {
      setLoadError(getApiErrorMessage(error, '系统设置加载失败，请稍后重试'))
    } finally {
      setLoading(false)
    }
  }, [applyLoadedSettings])

  const loadSsoSettings = useCallback(async () => {
    setSsoLoading(true)
    setSsoError('')
    try {
      const { data } = await apiClient.get<OAuthSettings>('/auth/oauth/settings')
      const normalized: OAuthSettings = {
        ...createDefaultSsoSettings(),
        ...data,
        allowedGroups: [...(data.allowedGroups ?? [])]
      }
      setSsoSettings(normalized)
      setSavedSsoSnapshot(JSON.stringify(normalized))
    } catch (error) {
      setSsoError(getApiErrorMessage(error, '单点登录设置加载失败'))
    } finally {
      setSsoLoading(false)
    }
  }, [])

  const startRetentionCleanupTracking = useCallback(
    (operation: CleanupOperation) => {
      useOperationsStore.getState().trackCleanup(operation, (settled) => {
        if (mountedRef.current) {
          setRetentionCleanupOperation(settled)
        }
        void loadSettings()
      })
      if (
        operation.status === 'completed' ||
        operation.status === 'failed' ||
        operation.status === 'cancelled'
      ) {
        setRetentionCleanupOperation(operation)
      } else {
        setRetentionCleanupOperation(null)
      }
    },
    [loadSettings]
  )

  useEffect(() => {
    mountedRef.current = true
    void loadSettings()
    void loadSsoSettings()

    return () => {
      mountedRef.current = false
      emailTestAbortRef.current?.abort()
      webhookTestAbortRef.current?.abort()
      ssoTestAbortRef.current?.abort()
      openListTestAbortRef.current?.abort()
      openListDirAbortRef.current?.abort()
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // Warn before closing the tab with unsaved settings.
  useEffect(() => {
    if (!isDirty) {
      return
    }
    const handler = (event: BeforeUnloadEvent) => {
      event.preventDefault()
      event.returnValue = ''
    }
    window.addEventListener('beforeunload', handler)
    return () => window.removeEventListener('beforeunload', handler)
  }, [isDirty])

  function handleSectionChange(value: string) {
    const nextSection = normalizeSettingSection(value) as SettingSection
    if (!SETTING_SECTIONS.includes(nextSection)) {
      return
    }
    void navigate({ to: '/settings/$section', params: { section: nextSection } })
  }

  function discardSettingsChanges() {
    if (!isDirty) {
      return
    }
    setPendingDiscard(true)
  }

  function confirmDiscardChanges() {
    if (savedSnapshot && systemDirty) {
      setForm(JSON.parse(savedSnapshot) as SettingsFormModel)
    }
    if (savedSsoSnapshot && ssoDirty) {
      setSsoSettings(JSON.parse(savedSsoSnapshot) as OAuthSettings)
    }
    toast.info('已放弃未保存的修改')
    setPendingDiscard(false)
  }

  async function saveAllSettings() {
    if (ssoDirty && !ssoSettings.enabled && !ssoSettings.allowLocalPasswordLogin) {
      toast.warning('未启用单点登录时不能关闭本地账号密码登录，否则将无法登录控制台')
      return
    }

    const saveSystem = systemDirty
    const saveSso = ssoDirty
    if (!saveSystem && !saveSso) {
      return
    }

    const tasks: Array<{ kind: 'system' | 'sso'; promise: Promise<void> }> = []

    if (saveSystem) {
      setSaving(true)
      const payload: SystemSettings = {
        ...form,
        platformRequestSettings: normalizePlatformRequestSettings(form.platformRequestSettings)
      }
      tasks.push({
        kind: 'system',
        promise: apiClient
          .put<SystemSettings>('/settings', payload)
          .then(({ data }) => {
            applyLoadedSettings(data)
          })
          .finally(() => {
            setSaving(false)
          })
      })
    }

    if (saveSso) {
      setSsoSaving(true)
      tasks.push({
        kind: 'sso',
        promise: apiClient
          .put<OAuthSettings>('/auth/oauth/settings', ssoSettings)
          .then(({ data }) => {
            const normalized: OAuthSettings = {
              ...createDefaultSsoSettings(),
              ...data,
              allowedGroups: [...(data.allowedGroups ?? [])]
            }
            setSsoSettings(normalized)
            setSavedSsoSnapshot(JSON.stringify(normalized))
          })
          .finally(() => {
            setSsoSaving(false)
          })
      })
    }

    const results = await Promise.allSettled(tasks.map((task) => task.promise))
    const failedMessages: string[] = []
    const succeededKinds: Array<'system' | 'sso'> = []

    results.forEach((result, index) => {
      const kind = tasks[index].kind
      if (result.status === 'fulfilled') {
        succeededKinds.push(kind)
      } else {
        const fallback =
          kind === 'system' ? '系统设置保存失败，请稍后重试' : '单点登录设置保存失败，请稍后重试'
        failedMessages.push(getApiErrorMessage(result.reason, fallback))
      }
    })

    if (failedMessages.length === 0) {
      toast.success(
        saveSystem && saveSso
          ? '系统与单点登录设置已保存'
          : saveSso
            ? '单点登录设置已保存'
            : '设置已保存'
      )
    } else if (succeededKinds.length > 0) {
      const savedLabel = succeededKinds.includes('system') ? '系统设置' : '单点登录设置'
      toast.warning(`${savedLabel}已保存，但另一项失败：${failedMessages.join('；')}`)
    } else {
      failedMessages.forEach((message) => toast.error(message))
    }
  }

  // Ctrl/Cmd+S shortcut to save unsaved settings
  const saveAllRef = useRef(saveAllSettings)
  saveAllRef.current = saveAllSettings
  useEffect(() => {
    if (!isDirty) return
    const onKeyDown = (event: KeyboardEvent) => {
      if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === 's') {
        event.preventDefault()
        if (!isSavingAny) {
          void saveAllRef.current()
        }
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [isDirty, isSavingAny])

  async function exportSettingsBackup() {
    setExportingSettings(true)

    try {
      const { data, headers } = await apiClient.get<Blob>('/settings/export', {
        responseType: 'blob'
      })
      const blob =
        data instanceof Blob ? data : new Blob([data], { type: 'application/json;charset=utf-8' })
      const downloadUrl = URL.createObjectURL(blob)
      const link = document.createElement('a')
      link.href = downloadUrl
      link.download =
        parseDownloadFileName(headers['content-disposition']) ??
        `live-recorder-settings-${Date.now()}.json`
      document.body.appendChild(link)
      link.click()
      link.remove()
      URL.revokeObjectURL(downloadUrl)
      toast.success('配置备份已导出')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '系统设置导出失败'))
    } finally {
      setExportingSettings(false)
    }
  }

  function triggerImportSettings() {
    settingsImportInput.current?.click()
  }

  async function importSettingsBackup(event: React.ChangeEvent<HTMLInputElement>) {
    const input = event.target
    const file = input.files?.[0]
    input.value = ''

    if (!file) {
      return
    }

    setImportingSettings(true)

    try {
      const payload = JSON.parse(await file.text())
      const { data } = await apiClient.post<SystemSettings>('/settings/import', payload)
      applyLoadedSettings(data)
      toast.success('配置备份已导入并生效')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '系统设置导入失败'))
    } finally {
      setImportingSettings(false)
    }
  }

  async function runRetentionCleanup() {
    setRetentionCleanupConfirmOpen(false)
    setRunningRetentionCleanup(true)

    try {
      const { data } = await apiClient.post<CleanupOperation>('/settings/retention/run-now')
      startRetentionCleanupTracking(data)
      toast.success('保留清理任务已提交，可在顶部进度栏查看或取消')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '保留清理执行失败'))
    } finally {
      setRunningRetentionCleanup(false)
    }
  }

  async function cancelRetentionCleanup(id: string) {
    await useOperationsStore.getState().cancelCleanup(id)
  }

  function clearTrackedRetentionCleanup() {
    if (retentionCleanupOperation) {
      useOperationsStore.getState().dismissCleanup(retentionCleanupOperation.id)
    }
    setRetentionCleanupOperation(null)
  }

  function cancelTestEmail() {
    emailTestAbortRef.current?.abort()
  }

  async function sendTestEmail() {
    emailTestAbortRef.current?.abort()
    const controller = new AbortController()
    emailTestAbortRef.current = controller
    setTestingEmail(true)

    try {
      await apiClient.post(
        '/settings/test-email',
        {
          emailSmtpHost: form.emailSmtpHost,
          emailSmtpPort: form.emailSmtpPort,
          emailUseSsl: form.emailUseSsl,
          emailUsername: form.emailUsername,
          emailPassword: form.emailPassword,
          emailFromAddress: form.emailFromAddress,
          emailFromDisplayName: form.emailFromDisplayName,
          emailToAddresses: form.emailToAddresses,
          emailLiveStartedSubjectTemplate: form.emailLiveStartedSubjectTemplate,
          emailLiveStartedBodyTemplateHtml: form.emailLiveStartedBodyTemplateHtml,
          emailExceptionSubjectTemplate: form.emailExceptionSubjectTemplate,
          emailExceptionBodyTemplateHtml: form.emailExceptionBodyTemplateHtml
        },
        { signal: controller.signal }
      )

      if (controller.signal.aborted) return
      toast.success('测试邮件已发送，请检查收件箱')
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) {
        if (mountedRef.current) {
          toast.info('已取消测试邮件')
        }
        return
      }
      toast.error(getApiErrorMessage(error, '测试邮件发送失败'))
    } finally {
      if (emailTestAbortRef.current === controller) {
        emailTestAbortRef.current = null
        if (mountedRef.current) {
          setTestingEmail(false)
        }
      }
    }
  }

  function buildScriptTestRequest(eventType: ScriptEventType) {
    if (eventType === 'live_started') {
      return {
        eventType,
        scriptMode: form.liveStartedScriptMode,
        scriptPath: form.liveStartedScriptPath,
        scriptContent: form.liveStartedScriptContent,
        timeoutSeconds: form.eventScriptTimeoutSeconds
      }
    }

    if (eventType === 'live_ended') {
      return {
        eventType,
        scriptMode: form.liveEndedScriptMode,
        scriptPath: form.liveEndedScriptPath,
        scriptContent: form.liveEndedScriptContent,
        timeoutSeconds: form.eventScriptTimeoutSeconds
      }
    }

    return {
      eventType,
      scriptMode: form.segmentCompletedScriptMode,
      scriptPath: form.segmentCompletedScriptPath,
      scriptContent: form.segmentCompletedScriptContent,
      timeoutSeconds: form.eventScriptTimeoutSeconds
    }
  }

  function canTestScript(eventType: ScriptEventType) {
    if (eventType === 'live_started') {
      return form.liveStartedScriptMode === 'inline'
        ? Boolean(form.liveStartedScriptContent.trim())
        : Boolean(form.liveStartedScriptPath.trim())
    }

    if (eventType === 'live_ended') {
      return form.liveEndedScriptMode === 'inline'
        ? Boolean(form.liveEndedScriptContent.trim())
        : Boolean(form.liveEndedScriptPath.trim())
    }

    return form.segmentCompletedScriptMode === 'inline'
      ? Boolean(form.segmentCompletedScriptContent.trim())
      : Boolean(form.segmentCompletedScriptPath.trim())
  }

  async function testEventScript(eventType: ScriptEventType) {
    setScriptTesting((prev) => ({ ...prev, [eventType]: true }))

    const job = await submitJob('/settings/test-event-script', buildScriptTestRequest(eventType), {
      successMessage: '已提交脚本测试任务，可在顶部进度栏取消',
      onSettled: (settledJob) => {
        if (!mountedRef.current) return
        if (settledJob.result) {
          setScriptTestResults((prev) => ({
            ...prev,
            [eventType]: settledJob.result as EventScriptTestResult
          }))
        } else if (settledJob.status === 'failed') {
          setScriptTestResults((prev) => ({
            ...prev,
            [eventType]: {
              success: false,
              message: settledJob.errorMessage ?? settledJob.message ?? '事件脚本测试失败'
            }
          }))
        }
        setScriptTesting((prev) => ({ ...prev, [eventType]: false }))
      }
    })

    if (!job) {
      setScriptTesting((prev) => ({ ...prev, [eventType]: false }))
    }
  }

  function cancelTestWebhook() {
    webhookTestAbortRef.current?.abort()
  }

  async function testWebhook() {
    webhookTestAbortRef.current?.abort()
    const controller = new AbortController()
    webhookTestAbortRef.current = controller
    setTestingWebhook(true)

    try {
      const { data } = await apiClient.post<WebhookTestResult>(
        '/settings/test-webhook',
        {
          webhookUrl: form.webhookUrl,
          webhookHeaders: form.webhookHeaders,
          webhookTimeoutSeconds: form.webhookTimeoutSeconds,
          webhookBodyTemplate: form.webhookBodyTemplate
        },
        { signal: controller.signal }
      )
      if (controller.signal.aborted) return
      setWebhookTestResult(data)
      if (data.success) {
        toast.success(data.message)
      } else {
        toast.warning(data.message)
      }
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) {
        if (mountedRef.current) {
          toast.info('已取消 Webhook 测试')
        }
        return
      }
      const result: WebhookTestResult = {
        success: false,
        message: getApiErrorMessage(error, 'Webhook 测试失败')
      }
      setWebhookTestResult(result)
      toast.error(result.message)
    } finally {
      if (webhookTestAbortRef.current === controller) {
        webhookTestAbortRef.current = null
        if (mountedRef.current) {
          setTestingWebhook(false)
        }
      }
    }
  }

  function addSsoGroup() {
    const value = ssoNewGroup.trim()
    if (
      !value ||
      ssoSettings.allowedGroups.some((item) => item.toLowerCase() === value.toLowerCase())
    ) {
      setSsoNewGroup('')
      return
    }

    setSsoSettings((prev) => ({ ...prev, allowedGroups: [...prev.allowedGroups, value] }))
    setSsoNewGroup('')
  }

  function removeSsoGroup(group: string) {
    setSsoSettings((prev) => ({
      ...prev,
      allowedGroups: prev.allowedGroups.filter((item) => item !== group)
    }))
  }

  function cancelTestSso() {
    ssoTestAbortRef.current?.abort()
  }

  async function testSsoSettings() {
    ssoTestAbortRef.current?.abort()
    const controller = new AbortController()
    ssoTestAbortRef.current = controller
    setSsoTesting(true)
    setSsoTestResult(null)
    try {
      const { data } = await apiClient.post<OAuthTestResult>(
        '/auth/oauth/test',
        { settings: ssoSettings },
        { signal: controller.signal }
      )
      if (controller.signal.aborted) return
      setSsoTestResult(data)
      if (data.success) {
        toast.success(data.message)
      } else {
        toast.warning(data.message)
      }
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) {
        if (mountedRef.current) {
          toast.info('已取消连接测试')
        }
        return
      }
      toast.error(getApiErrorMessage(error, '连接测试失败'))
    } finally {
      if (ssoTestAbortRef.current === controller) {
        ssoTestAbortRef.current = null
        if (mountedRef.current) {
          setSsoTesting(false)
        }
      }
    }
  }

  async function changePassword() {
    if (!pwdForm.currentPassword) {
      setPwdError('请输入当前密码')
      return
    }
    if (!pwdForm.newPassword) {
      setPwdError('请输入新密码')
      return
    }
    if (pwdForm.newPassword.length < 6) {
      setPwdError('密码至少需要 6 个字符')
      return
    }
    if (pwdForm.confirmPassword !== pwdForm.newPassword) {
      setPwdError('两次输入的密码不一致')
      return
    }
    setPwdError('')

    setChangingPassword(true)
    try {
      await useAuthStore
        .getState()
        .changePassword(pwdForm.currentPassword, pwdForm.newPassword)
      toast.success('密码已更新，请重新登录')
      setPwdForm({ currentPassword: '', newPassword: '', confirmPassword: '' })
      void navigate({ to: '/login', replace: true })
    } catch (error) {
      toast.error(getApiErrorMessage(error, '密码修改失败，请稍后重试'))
    } finally {
      setChangingPassword(false)
    }
  }

  function buildOpenListConnectionPayload() {
    return {
      baseUrl: form.openListUpload.baseUrl,
      username: form.openListUpload.username,
      password: form.openListUpload.password,
      sourcePath: form.openListUpload.sourcePath,
      destinationPath: form.openListUpload.destinationPath
    }
  }

  function cancelTestOpenList() {
    openListTestAbortRef.current?.abort()
  }

  async function testOpenListConnection() {
    openListTestAbortRef.current?.abort()
    const controller = new AbortController()
    openListTestAbortRef.current = controller
    setTestingOpenList(true)

    try {
      const { data } = await apiClient.post<OpenListConnectionTestResult>(
        '/settings/openlist/test',
        buildOpenListConnectionPayload(),
        { signal: controller.signal }
      )
      if (controller.signal.aborted) return
      setOpenListTestResult(data)
      if (data.success) {
        toast.success(data.message)
      } else {
        toast.warning(data.message)
      }
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) {
        if (mountedRef.current) {
          toast.info('已取消连接测试')
        }
        return
      }
      setOpenListTestResult(null)
      toast.error(getApiErrorMessage(error, 'OpenList 连接测试失败'))
    } finally {
      if (openListTestAbortRef.current === controller) {
        openListTestAbortRef.current = null
        if (mountedRef.current) {
          setTestingOpenList(false)
        }
      }
    }
  }

  function cancelOpenListDirectories() {
    openListDirAbortRef.current?.abort()
  }

  function closeOpenListDirectoryDialog() {
    openListDirAbortRef.current?.abort()
    setOpenListDirectoryDialogVisible(false)
  }

  async function loadOpenListDirectories(path: string) {
    openListDirAbortRef.current?.abort()
    const controller = new AbortController()
    openListDirAbortRef.current = controller
    setOpenListDirectoryLoading(true)

    try {
      const { data } = await apiClient.post<OpenListDirectoryListResult>(
        '/settings/openlist/directories',
        {
          ...buildOpenListConnectionPayload(),
          path: normalizeOpenListPath(path)
        },
        { signal: controller.signal }
      )
      if (controller.signal.aborted) return
      setOpenListCurrentDirectory(data.path)
      setOpenListCurrentDirectoryCanWrite(data.canWrite)
      setOpenListDirectories(data.directories)
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) return
      toast.error(getApiErrorMessage(error, 'OpenList 目录加载失败'))
    } finally {
      if (openListDirAbortRef.current === controller) {
        openListDirAbortRef.current = null
        if (mountedRef.current) {
          setOpenListDirectoryLoading(false)
        }
      }
    }
  }

  async function openOpenListDirectoryPicker(target: 'source' | 'destination') {
    setOpenListDirectoryPickerTarget(target)
    setOpenListDirectoryDialogVisible(true)
    const configuredPath =
      target === 'source'
        ? form.openListUpload.sourcePath
        : form.openListUpload.destinationPath
    await loadOpenListDirectories(configuredPath || '/')
  }

  function selectOpenListCurrentDirectory() {
    if (openListDirectoryLoading) {
      return
    }
    if (openListDirectoryPickerTarget === 'destination' && !openListCurrentDirectoryCanWrite) {
      toast.warning('该目录未声明写入权限，请选择可写的归档目录')
      return
    }

    setForm((prev) => ({
      ...prev,
      openListUpload: {
        ...prev.openListUpload,
        ...(openListDirectoryPickerTarget === 'source'
          ? { sourcePath: openListCurrentDirectory }
          : {
              destinationPath: openListCurrentDirectory,
              basePath: openListCurrentDirectory
            })
      }
    }))

    closeOpenListDirectoryDialog()
  }

  function updatePlatform(
    key: string,
    updater: (current: PlatformRequestSettings) => PlatformRequestSettings
  ) {
    setForm((prev) => ({
      ...prev,
      platformRequestSettings: {
        ...prev.platformRequestSettings,
        [key]: updater(prev.platformRequestSettings[key])
      }
    }))
  }

  const renderScriptTestResult = (eventType: ScriptEventType) => {
    const result = scriptTestResults[eventType]
    if (!result) {
      return null
    }

    return (
      <TestResultBox tone={result.success ? 'success' : 'warning'} title={result.message}>
        {result.detail && (
          <div className='text-xs break-words whitespace-pre-wrap'>{result.detail}</div>
        )}
        {result.customLogOutput && (
          <div className='text-xs break-words whitespace-pre-wrap'>
            自定义日志输出：{result.customLogOutput}
          </div>
        )}
      </TestResultBox>
    )
  }

  const renderScriptSection = (
    eventType: ScriptEventType,
    title: string,
    subtitle: string,
    options: {
      enabled: boolean
      onEnabledChange: (checked: boolean) => void
      mode: string
      onModeChange: (mode: string) => void
      path: string
      onPathChange: (path: string) => void
      content: string
      onContentChange: (content: string) => void
      pathPlaceholder: string
      contentPlaceholder: string
      rows?: number
      extra?: React.ReactNode
    }
  ) => {
    const masterDisabled = !form.enableEventScripts
    const sectionDisabled = masterDisabled || !options.enabled
    const canTest = canTestScript(eventType)
    const testDisabledReason = masterDisabled
      ? '请先启用事件脚本总开关'
      : !options.enabled
        ? `请先启用${title}事件脚本`
        : !canTest
          ? options.mode === 'inline'
            ? '请先填写脚本文本'
            : '请先填写脚本路径'
          : undefined

    return (
      <section
        className={cn(
          'grid gap-3 rounded-xl border bg-muted/30 p-4 transition-opacity',
          masterDisabled && 'opacity-70'
        )}
      >
        <div className='flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between'>
          <div className='space-y-1'>
            <h4 className='text-sm font-semibold'>{title}</h4>
            <p className='text-xs text-muted-foreground'>{subtitle}</p>
          </div>
          <div className='flex flex-wrap items-center gap-2'>
            <label
              className={cn(
                'inline-flex h-8 cursor-pointer items-center gap-2 rounded-md border bg-background px-2.5 text-xs font-medium',
                masterDisabled && 'cursor-not-allowed opacity-60'
              )}
            >
              <span>启用</span>
              <Switch
                aria-label={`${title}启用`}
                checked={options.enabled}
                disabled={masterDisabled}
                onCheckedChange={options.onEnabledChange}
              />
            </label>
            <Select
              value={options.mode}
              onValueChange={options.onModeChange}
              disabled={sectionDisabled}
            >
              <SelectTrigger
                className='h-8 w-[112px] bg-background text-xs'
                aria-label={`${title}脚本模式`}
                disabled={sectionDisabled}
              >
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {EVENT_SCRIPT_MODE_OPTIONS.map((option) => (
                  <SelectItem key={option.value} value={option.value}>
                    {option.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            <HintTooltip content={testDisabledReason}>
              <Button
                size='sm'
                variant='outline'
                disabled={sectionDisabled || scriptTesting[eventType] || !canTest}
                onClick={() => void testEventScript(eventType)}
              >
                {scriptTesting[eventType] ? (
                  <Loader2 className='size-3.5 animate-spin' />
                ) : (
                  <Play className='size-3.5' />
                )}
                测试脚本
              </Button>
            </HintTooltip>
          </div>
        </div>

        {options.extra}

        {options.mode === 'path' ? (
          <Field label='脚本路径'>
            <Input
              value={options.path}
              disabled={sectionDisabled}
              onChange={(event) => options.onPathChange(event.target.value)}
              placeholder={options.pathPlaceholder}
              className='bg-background'
            />
          </Field>
        ) : (
          <Field label='脚本文本'>
            <Textarea
              rows={options.rows ?? 6}
              value={options.content}
              disabled={sectionDisabled}
              onChange={(event) => options.onContentChange(event.target.value)}
              placeholder={options.contentPlaceholder}
              className='bg-background font-mono text-xs'
            />
          </Field>
        )}

        {renderScriptTestResult(eventType)}
      </section>
    )
  }

  return (
    <Main>
      <div className={isDirty ? 'flex flex-col gap-5 pb-24' : 'flex flex-col gap-5 pb-6'}>
        <PageHeader
          title='系统设置'
          actions={
            <>
              <label className='flex h-9 cursor-pointer items-center gap-2 rounded-md border bg-card px-3 text-xs font-medium text-muted-foreground transition-colors hover:bg-accent/50 hover:text-foreground'>
                <span>高级设置</span>
                <Switch
                  aria-label='显示高级设置'
                  checked={showAdvancedSettings}
                  onCheckedChange={setShowAdvancedSettings}
                />
              </label>
              <Button
                variant='outline'
                disabled={exportingSettings}
                onClick={() => void exportSettingsBackup()}
              >
                {exportingSettings ? (
                  <Loader2 className='size-4 animate-spin' />
                ) : (
                  <Download className='size-4' />
                )}
                导出配置
              </Button>
              <Button
                variant='outline'
                disabled={importingSettings}
                onClick={triggerImportSettings}
              >
                {importingSettings ? (
                  <Loader2 className='size-4 animate-spin' />
                ) : (
                  <Upload className='size-4' />
                )}
                导入配置
              </Button>
            </>
          }
        />

        <input
          ref={settingsImportInput}
          type='file'
          accept='application/json,.json'
          className='hidden'
          onChange={(event) => void importSettingsBackup(event)}
        />

        {loadError && (
          <LoadErrorAlert
            message={loadError}
            onRetry={() => void loadSettings()}
            retrying={loading}
          />
        )}

        {loading && !loadedOnce ? (
          <div className='grid gap-3'>
            <Skeleton className='h-10 w-full rounded-lg' />
            <Skeleton className='h-72 w-full rounded-xl' />
            <Skeleton className='h-56 w-full rounded-xl' />
          </div>
        ) : (
          <Tabs
            value={activeSection}
            onValueChange={handleSectionChange}
            className='grid min-w-0 grid-cols-1 gap-4 lg:grid-cols-[208px_minmax(0,1fr)] lg:items-start lg:gap-8'
          >
            <div className='relative min-w-0 lg:sticky lg:top-20'>
              <TabsList className='no-scrollbar flex h-auto w-full min-w-0 flex-nowrap items-center justify-start gap-1 overflow-x-auto rounded-xl border bg-muted/40 p-1 pe-6 lg:w-52 lg:flex-col lg:items-stretch lg:gap-0.5 lg:overflow-visible lg:rounded-none lg:border-0 lg:bg-transparent lg:p-0'>
                {SETTINGS_SYSTEM_NAV_ITEMS.map((item) => (
                  <TabsTrigger
                    key={item.value}
                    value={item.value}
                    className='h-8 shrink-0 flex-none justify-start gap-2.5 rounded-lg border-0 px-3 text-[13px] font-normal text-muted-foreground shadow-none hover:bg-accent/70 hover:text-foreground data-[state=active]:bg-background data-[state=active]:font-medium data-[state=active]:text-foreground data-[state=active]:shadow-xs dark:text-muted-foreground dark:data-[state=active]:border-transparent dark:data-[state=active]:bg-muted dark:data-[state=active]:text-foreground lg:h-9 lg:data-[state=active]:bg-muted lg:data-[state=active]:shadow-none'
                  >
                    <item.icon className='size-4 shrink-0 opacity-80' />
                    <span>{item.label}</span>
                    {dirtySectionSet.has(item.value) && (
                      <Tooltip>
                        <TooltipTrigger asChild>
                          <span
                            className='ms-auto size-1.5 shrink-0 rounded-full bg-amber-500'
                            aria-label={`${item.label}有未保存的修改`}
                          />
                        </TooltipTrigger>
                        <TooltipContent>有未保存的修改</TooltipContent>
                      </Tooltip>
                    )}
                  </TabsTrigger>
                ))}
                <div
                  aria-hidden='true'
                  className='mx-1 h-5 w-px shrink-0 bg-border lg:mx-0 lg:my-2 lg:h-px lg:w-full'
                />
                <div className='hidden px-3 pb-1 text-[11px] font-medium text-muted-foreground/70 lg:block'>
                  账号与认证
                </div>
                {SETTINGS_AUTH_NAV_ITEMS.map((item) => (
                  <TabsTrigger
                    key={item.value}
                    value={item.value}
                    className='h-8 shrink-0 flex-none justify-start gap-2.5 rounded-lg border-0 px-3 text-[13px] font-normal text-muted-foreground shadow-none hover:bg-accent/70 hover:text-foreground data-[state=active]:bg-background data-[state=active]:font-medium data-[state=active]:text-foreground data-[state=active]:shadow-xs dark:text-muted-foreground dark:data-[state=active]:border-transparent dark:data-[state=active]:bg-muted dark:data-[state=active]:text-foreground lg:h-9 lg:data-[state=active]:bg-muted lg:data-[state=active]:shadow-none'
                  >
                    <item.icon className='size-4 shrink-0 opacity-80' />
                    <span>{item.label}</span>
                    {dirtySectionSet.has(item.value) && (
                      <Tooltip>
                        <TooltipTrigger asChild>
                          <span
                            className='ms-auto size-1.5 shrink-0 rounded-full bg-amber-500'
                            aria-label={`${item.label}有未保存的修改`}
                          />
                        </TooltipTrigger>
                        <TooltipContent>有未保存的修改</TooltipContent>
                      </Tooltip>
                    )}
                  </TabsTrigger>
                ))}
              </TabsList>
              <div
                aria-hidden='true'
                className='pointer-events-none absolute inset-y-px inset-e-px w-8 rounded-e-xl bg-gradient-to-l from-background/90 to-transparent lg:hidden'
              />
            </div>

            <div className='min-w-0 flex-1'>
              {/* RECORDING_TAB */}
              <TabsContent value='recording' className='grid gap-4'>
                <Card className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <SlidersHorizontal className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>录制基础</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>ffmpeg 路径、默认画质、目录命名与录制超时等核心参数。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='space-y-5 p-4 sm:p-6'>
                    <div className='grid gap-4 md:grid-cols-2'>
                      <Field label='ffmpeg 路径' htmlFor='setting-ffmpeg-path'>
                        <Input
                          id='setting-ffmpeg-path'
                          value={form.ffmpegPath}
                          onChange={(event) => updateForm({ ffmpegPath: event.target.value })}
                        />
                      </Field>
                      <Field label='输出根目录' htmlFor='setting-output-root'>
                        <Input
                          id='setting-output-root'
                          value={form.outputRoot}
                          onChange={(event) => updateForm({ outputRoot: event.target.value })}
                        />
                      </Field>
                      <Field label='默认画质'>
                        <Select
                          value={form.defaultQuality}
                          onValueChange={(value) => updateForm({ defaultQuality: value })}
                        >
                          <SelectTrigger className='w-full' aria-label='默认画质'>
                            <SelectValue />
                          </SelectTrigger>
                          <SelectContent>
                            {qualityOptionList.map((option) => (
                              <SelectItem key={option.value} value={option.value}>
                                {option.label}
                              </SelectItem>
                            ))}
                          </SelectContent>
                        </Select>
                      </Field>
                      <Field label='输出格式'>
                        <Select
                          value={String(form.defaultOutputFormat)}
                          onValueChange={(value) =>
                            updateForm({ defaultOutputFormat: Number(value) })
                          }
                        >
                          <SelectTrigger className='w-full' aria-label='输出格式'>
                            <SelectValue />
                          </SelectTrigger>
                          <SelectContent>
                            {Object.entries(outputFormatLabelMap).map(([value, label]) => (
                              <SelectItem key={value} value={value}>
                                {label}
                              </SelectItem>
                            ))}
                          </SelectContent>
                        </Select>
                      </Field>
                      <Field label='保存模式'>
                        <Select
                          value={String(form.saveMode)}
                          onValueChange={(value) => updateForm({ saveMode: Number(value) })}
                        >
                          <SelectTrigger className='w-full' aria-label='保存模式'>
                            <SelectValue />
                          </SelectTrigger>
                          <SelectContent>
                            {Object.entries(saveModeLabelMap).map(([value, label]) => (
                              <SelectItem key={value} value={value}>
                                {label}
                              </SelectItem>
                            ))}
                          </SelectContent>
                        </Select>
                      </Field>
                      <Field label='录制模板'>
                        <Select
                          value={String(form.recordingTemplate)}
                          onValueChange={(value) =>
                            updateForm({ recordingTemplate: Number(value) })
                          }
                        >
                          <SelectTrigger className='w-full' aria-label='录制模板'>
                            <SelectValue />
                          </SelectTrigger>
                          <SelectContent>
                            {Object.entries(recordingTemplateLabelMap).map(([value, label]) => (
                              <SelectItem key={value} value={value}>
                                {label}
                              </SelectItem>
                            ))}
                          </SelectContent>
                        </Select>
                      </Field>
                      <Field
                        label='分段时长（分钟）'
                        htmlFor='setting-segment-duration'
                        hint={form.saveMode === 0 ? '当前为单文件模式，切换到分段模式后生效' : undefined}
                      >
                        <NumberInput
                          id='setting-segment-duration'
                          value={form.segmentDurationMinutes}
                          min={1}
                          max={720}
                          disabled={form.saveMode === 0}
                          onChange={(value) => updateForm({ segmentDurationMinutes: value })}
                        />
                      </Field>
                      <Field label='最大重连延迟（秒）' htmlFor='setting-reconnect-delay'>
                        <NumberInput
                          id='setting-reconnect-delay'
                          value={form.reconnectDelayMaxSeconds}
                          min={1}
                          max={300}
                          disabled={!form.enableAutoReconnect}
                          onChange={(value) => updateForm({ reconnectDelayMaxSeconds: value })}
                        />
                      </Field>
                      <Field label='最大并发转码任务数' htmlFor='setting-max-transcode'>
                        <NumberInput
                          id='setting-max-transcode'
                          value={form.maxConcurrentFfmpegTranscodeTasks}
                          min={1}
                          max={16}
                          onChange={(value) =>
                            updateForm({ maxConcurrentFfmpegTranscodeTasks: value })
                          }
                        />
                      </Field>
                      <Field label='MP4 转码超时（分钟）' htmlFor='setting-finalize-timeout'>
                        <NumberInput
                          id='setting-finalize-timeout'
                          value={form.mp4FinalizeTimeoutMinutes}
                          min={1}
                          max={1440}
                          onChange={(value) => updateForm({ mp4FinalizeTimeoutMinutes: value })}
                        />
                      </Field>
                      <Field
                        label='读写超时（秒）'
                        htmlFor='setting-rw-timeout'
                        hint={`支持 0.1–60 秒（实际写入 FFmpeg -rw_timeout：${form.readWriteTimeoutMilliseconds} 微秒）`}
                      >
                        <NumberInput
                          id='setting-rw-timeout'
                          value={Number((form.readWriteTimeoutMilliseconds / 1_000_000).toFixed(2))}
                          min={0.1}
                          max={60}
                          step={1}
                          onChange={(seconds) =>
                            updateForm({
                              readWriteTimeoutMilliseconds: Math.round(seconds * 1_000_000)
                            })
                          }
                        />
                      </Field>
                    </div>
                    <div className='grid gap-4 md:grid-cols-2'>
                      <SwitchField
                        label='别名用于录制目录'
                        checked={form.useAliasForStorage}
                        onCheckedChange={(checked) => updateForm({ useAliasForStorage: checked })}
                      />
                      <SwitchField
                        label='启用 ffmpeg 自动重连'
                        checked={form.enableAutoReconnect}
                        onCheckedChange={(checked) => updateForm({ enableAutoReconnect: checked })}
                      />
                    </div>
                  </CardContent>
                </Card>

                <Card className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <RefreshCw className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>后台巡检</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>定时检测直播间状态，开播后自动开始录制。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='p-4 sm:p-6'>
                    <div className='grid gap-4 md:grid-cols-3'>
                      <SwitchField
                        label='启用后台巡检'
                        checked={form.enableBackgroundPolling}
                        onCheckedChange={(checked) =>
                          updateForm({ enableBackgroundPolling: checked })
                        }
                      />
                      <SwitchField
                        label='检测到开播后自动录制'
                        checked={form.autoStartRecordingOnLive}
                        disabled={!form.enableBackgroundPolling}
                        onCheckedChange={(checked) =>
                          updateForm({ autoStartRecordingOnLive: checked })
                        }
                      />
                      <Field label='轮询间隔（秒）' htmlFor='setting-polling-interval'>
                        <NumberInput
                          id='setting-polling-interval'
                          value={form.pollingIntervalSeconds}
                          min={10}
                          max={3600}
                          disabled={!form.enableBackgroundPolling}
                          onChange={(value) => updateForm({ pollingIntervalSeconds: value })}
                        />
                      </Field>
                    </div>
                  </CardContent>
                </Card>

                <Card className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <HardDrive className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>存储保护</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>磁盘空间不足时暂停录制，空间恢复后自动继续。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='space-y-5 p-4 sm:p-6'>
                    <div className='grid gap-4 md:grid-cols-2'>
                      <SwitchField
                        label='启用存储保护'
                        checked={form.enableStorageGuard}
                        onCheckedChange={(checked) => updateForm({ enableStorageGuard: checked })}
                        className='md:col-span-2 md:max-w-xs'
                      />
                      <Field
                        label='暂停阈值：空闲空间低于 (MB)'
                        htmlFor='setting-pause-threshold'
                      >
                        <NumberInput
                          id='setting-pause-threshold'
                          value={form.pauseRecordingWhenFreeSpaceBelowMegabytes}
                          min={0}
                          max={1048576}
                          disabled={!form.enableStorageGuard}
                          onChange={(value) =>
                            updateForm({ pauseRecordingWhenFreeSpaceBelowMegabytes: value })
                          }
                        />
                      </Field>
                      <Field
                        label='恢复阈值：空闲空间高于 (MB)'
                        htmlFor='setting-resume-threshold'
                      >
                        <NumberInput
                          id='setting-resume-threshold'
                          value={form.resumeRecordingWhenFreeSpaceAboveMegabytes}
                          min={0}
                          max={1048576}
                          disabled={!form.enableStorageGuard}
                          onChange={(value) =>
                            updateForm({ resumeRecordingWhenFreeSpaceAboveMegabytes: value })
                          }
                        />
                      </Field>
                      <Field
                        label='绿色水位线：剩余空间高于 (%)'
                        htmlFor='setting-green-threshold'
                        hint='高于此比例时正常录制，低于时拒绝新录制'
                      >
                        <NumberInput
                          id='setting-green-threshold'
                          value={form.storageGreenThresholdPercent}
                          min={10}
                          max={90}
                          step={5}
                          disabled={!form.enableStorageGuard}
                          onChange={(value) =>
                            updateForm({ storageGreenThresholdPercent: value })
                          }
                        />
                      </Field>
                      <Field
                        label='红色水位线：剩余空间低于 (%)'
                        htmlFor='setting-red-threshold'
                        hint='低于此比例时暂停录制；空间满足安全余量时仍允许 MP4 收尾，上传继续'
                      >
                        <NumberInput
                          id='setting-red-threshold'
                          value={form.storageRedThresholdPercent}
                          min={5}
                          max={Math.max(5, form.storageGreenThresholdPercent - 5)}
                          step={5}
                          disabled={!form.enableStorageGuard}
                          onChange={(value) =>
                            updateForm({ storageRedThresholdPercent: value })
                          }
                        />
                      </Field>
                    </div>
                  </CardContent>
                </Card>

                {showAdvancedSettings && (
                  <Card className='gap-0 overflow-hidden py-0'>
                    <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                      <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                        <Trash2 className='size-4' />
                      </span>
                      <div className='min-w-0'>
                        <CardTitle className='text-sm font-semibold'>保留清理</CardTitle>
                        <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>按保留天数自动清理过期录制及关联文件。</p>
                      </div>
                    </CardHeader>
                    <CardContent className='space-y-5 p-4 sm:p-6'>
                      <div className='grid gap-4 md:grid-cols-4'>
                        <SwitchField
                          label='启用自动清理'
                          checked={form.enableRetentionCleanup}
                          onCheckedChange={(checked) =>
                            updateForm({ enableRetentionCleanup: checked })
                          }
                        />
                        <Field label='保留天数' htmlFor='setting-retention-days'>
                          <NumberInput
                            id='setting-retention-days'
                            value={form.retentionDays}
                            min={1}
                            max={3650}
                            disabled={!form.enableRetentionCleanup}
                            onChange={(value) => updateForm({ retentionDays: value })}
                          />
                        </Field>
                        <SwitchField
                          label='删除磁盘文件'
                          checked={form.retentionDeleteFiles}
                          disabled={!form.enableRetentionCleanup}
                          onCheckedChange={(checked) =>
                            updateForm({ retentionDeleteFiles: checked })
                          }
                        />
                        <SwitchField
                          label='仅清理已上传任务'
                          checked={form.retentionRequireUploadSuccess}
                          disabled={!form.enableRetentionCleanup}
                          onCheckedChange={(checked) =>
                            updateForm({ retentionRequireUploadSuccess: checked })
                          }
                        />
                      </div>

                      <div className='grid gap-4 md:grid-cols-2'>
                        <Field label='视频文件条件'>
                          <Select
                            value={form.retentionVideoFileCondition}
                            disabled={!form.enableRetentionCleanup}
                            onValueChange={(value) =>
                              updateForm({
                                retentionVideoFileCondition:
                                  value as SettingsFormModel['retentionVideoFileCondition']
                              })
                            }
                          >
                            <SelectTrigger
                              className='w-full'
                              aria-label='视频文件条件'
                              disabled={!form.enableRetentionCleanup}
                            >
                              <SelectValue />
                            </SelectTrigger>
                            <SelectContent>
                              {RETENTION_VIDEO_FILE_OPTIONS.map((option) => (
                                <SelectItem key={option.value} value={option.value}>
                                  {option.label}
                                </SelectItem>
                              ))}
                            </SelectContent>
                          </Select>
                        </Field>
                        <Field label='任务状态条件（所有分片）'>
                          <div
                            className={cn(
                              'flex flex-wrap gap-2 rounded-lg border p-2.5',
                              !form.enableRetentionCleanup && 'opacity-60'
                            )}
                          >
                            {RETENTION_TASK_STATUS_OPTIONS.map((option) => {
                              const checked = form.retentionTaskStatuses.includes(option.value)
                              return (
                                <label
                                  key={option.value}
                                  className={cn(
                                    'flex items-center gap-1.5 rounded-md border px-2 py-1 text-xs transition-colors',
                                    form.enableRetentionCleanup
                                      ? 'cursor-pointer hover:bg-muted/60'
                                      : 'cursor-not-allowed'
                                  )}
                                >
                                  <Checkbox
                                    checked={checked}
                                    disabled={!form.enableRetentionCleanup}
                                    onCheckedChange={(next) => {
                                      updateForm({
                                        retentionTaskStatuses:
                                          next === true
                                            ? [...form.retentionTaskStatuses, option.value]
                                            : form.retentionTaskStatuses.filter(
                                                (item) => item !== option.value
                                              )
                                      })
                                    }}
                                  />
                                  {option.label}
                                </label>
                              )
                            })}
                            {form.retentionTaskStatuses.length === 0 && (
                              <span className='px-1 text-xs text-muted-foreground'>任意状态</span>
                            )}
                          </div>
                        </Field>
                      </div>

                      <div className='flex items-center justify-end'>
                        <Button
                          size='sm'
                          variant='outline'
                          disabled={runningRetentionCleanup}
                          onClick={() => setRetentionCleanupConfirmOpen(true)}
                        >
                          {runningRetentionCleanup ? (
                            <Loader2 className='size-3.5 animate-spin' />
                          ) : (
                            <Play className='size-3.5' />
                          )}
                          立即执行清理
                        </Button>
                      </div>

                      {retentionCleanupOperation && (
                        <TestResultBox
                          tone={
                            retentionCleanupOperation.status === 'failed'
                              ? 'error'
                              : retentionCleanupOperation.warnings.length > 0
                                ? 'warning'
                                : 'success'
                          }
                          title={`当前清理任务 · ${RETENTION_CLEANUP_STATUS_LABELS[retentionCleanupOperation.status]}`}
                        >
                          <div className='flex flex-wrap items-center gap-x-3 gap-y-1 text-xs leading-relaxed'>
                            <span className='tabular-nums'>进度 {retentionCleanupProgressText}</span>
                            <span>{retentionCleanupSummary}</span>
                          </div>
                          {retentionCleanupOperation.errorMessage && (
                            <div className='text-xs break-words text-destructive'>
                              {retentionCleanupOperation.errorMessage}
                            </div>
                          )}
                          {retentionCleanupWarningsPreview.length > 0 && (
                            <ul className='list-disc space-y-0.5 pl-5 text-xs'>
                              {retentionCleanupWarningsPreview.map((warning) => (
                                <li key={warning}>{warning}</li>
                              ))}
                            </ul>
                          )}
                          <div className='flex items-center justify-end'>
                            {retentionCleanupFinished ? (
                              <Button
                                size='sm'
                                variant='ghost'
                                onClick={clearTrackedRetentionCleanup}
                              >
                                关闭
                              </Button>
                            ) : retentionCleanupOperation.canCancel ? (
                              <Button
                                size='sm'
                                variant='destructive'
                                onClick={() =>
                                  void cancelRetentionCleanup(retentionCleanupOperation.id)
                                }
                              >
                                取消清理
                              </Button>
                            ) : (
                              <span className='rounded-md border bg-background px-2 py-0.5 text-xs'>
                                {RETENTION_CLEANUP_STATUS_LABELS[retentionCleanupOperation.status]}
                              </span>
                            )}
                          </div>
                        </TestResultBox>
                      )}
                    </CardContent>
                  </Card>
                )}

                <Card className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <MessageSquare className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>弹幕录制</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>控制弹幕轮询频率与留存范围。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='p-4 sm:p-6'>
                    <div className='grid gap-4 md:grid-cols-2'>
                      <SwitchField
                        label='启用弹幕录制'
                        checked={form.enableDanmakuRecording}
                        onCheckedChange={(checked) =>
                          updateForm({ enableDanmakuRecording: checked })
                        }
                      />
                      <SwitchField
                        label='记录非聊天事件'
                        checked={form.danmakuIncludeNonChatEvents}
                        disabled={!form.enableDanmakuRecording}
                        onCheckedChange={(checked) =>
                          updateForm({ danmakuIncludeNonChatEvents: checked })
                        }
                      />
                      <Field label='最小轮询间隔（毫秒）' htmlFor='setting-danmaku-poll'>
                        <NumberInput
                          id='setting-danmaku-poll'
                          value={form.danmakuMinPollIntervalMilliseconds}
                          min={100}
                          max={60000}
                          disabled={!form.enableDanmakuRecording}
                          onChange={(value) =>
                            updateForm({ danmakuMinPollIntervalMilliseconds: value })
                          }
                        />
                      </Field>
                      <Field label='最大重试延迟（秒）' htmlFor='setting-danmaku-retry'>
                        <NumberInput
                          id='setting-danmaku-retry'
                          value={form.danmakuRetryDelayMaxSeconds}
                          min={1}
                          max={300}
                          disabled={!form.enableDanmakuRecording}
                          onChange={(value) =>
                            updateForm({ danmakuRetryDelayMaxSeconds: value })
                          }
                        />
                      </Field>
                    </div>
                  </CardContent>
                </Card>

                {showAdvancedSettings && (
                  <Card className='gap-0 overflow-hidden py-0'>
                    <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                      <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                        <FolderTree className='size-4' />
                      </span>
                      <div className='min-w-0'>
                        <CardTitle className='text-sm font-semibold'>路径模板</CardTitle>
                        <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>自定义输出目录结构与文件命名规则。</p>
                      </div>
                    </CardHeader>
                    <CardContent className='space-y-5 p-4 sm:p-6'>
                      <Field label='目录模板' htmlFor='setting-directory-template'>
                        <Input
                          id='setting-directory-template'
                          value={form.outputDirectoryTemplate}
                          onChange={(event) =>
                            updateForm({ outputDirectoryTemplate: event.target.value })
                          }
                          placeholder='{platform}/{yyyy}/{MM}/{dd}/{anchor}'
                          className='font-mono text-xs'
                        />
                      </Field>
                      <Field label='输出文件名模板' htmlFor='setting-file-template'>
                        <Input
                          id='setting-file-template'
                          value={form.outputFileNameTemplate}
                          onChange={(event) =>
                            updateForm({ outputFileNameTemplate: event.target.value })
                          }
                          placeholder='{HHmmss}_{quality}_{anchor}_{title}_{roomId}{segmentSuffix}'
                          className='font-mono text-xs'
                        />
                      </Field>

                      <div className='grid gap-2'>
                        <div className='text-xs font-medium text-muted-foreground'>可用变量（点击复制）</div>
                        <TokenChips tokens={OUTPUT_TEMPLATE_TOKENS} />
                      </div>
                    </CardContent>
                  </Card>
                )}
              </TabsContent>
              {/* UPLOAD_TAB */}
              <TabsContent value='upload' className='grid gap-4'>
                <Card className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <CloudUpload className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>上传与归档</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>将录制文件同步到 WebDAV、S3 或 OpenList。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='space-y-5 p-4 sm:p-6'>
                    <div className='grid gap-4 md:grid-cols-3'>
                      <SwitchField
                        label='启用上传'
                        checked={form.enableFileUpload}
                        onCheckedChange={(checked) => updateForm({ enableFileUpload: checked })}
                      />
                      <SwitchField
                        label='自动上传'
                        checked={form.enableAutoUpload}
                        disabled={!form.enableFileUpload}
                        onCheckedChange={(checked) => updateForm({ enableAutoUpload: checked })}
                      />
                      <SwitchField
                        label='上传后删本地'
                        checked={form.deleteLocalFilesAfterUpload}
                        disabled={!form.enableFileUpload}
                        onCheckedChange={(checked) =>
                          updateForm({ deleteLocalFilesAfterUpload: checked })
                        }
                      />
                    </div>
                    <div className='grid gap-4 md:grid-cols-3'>
                      <Field label='上传目标'>
                        <Select
                          value={String(form.uploadTarget)}
                          disabled={!form.enableFileUpload}
                          onValueChange={(value) => updateForm({ uploadTarget: Number(value) })}
                        >
                          <SelectTrigger className='w-full' aria-label='上传目标' disabled={!form.enableFileUpload}>
                            <SelectValue />
                          </SelectTrigger>
                          <SelectContent>
                            {UPLOAD_TARGET_OPTIONS.map((option) => (
                              <SelectItem key={option.value} value={String(option.value)}>
                                {option.label}
                              </SelectItem>
                            ))}
                          </SelectContent>
                        </Select>
                      </Field>
                    </div>

                    {form.enableFileUpload && form.uploadTarget === 1 && (
                      <section className='grid gap-4 rounded-xl border bg-muted/30 p-4'>
                        <div className='space-y-1 border-b pb-3'>
                          <h4 className='text-sm font-semibold'>WebDAV 目标</h4>
                          <p className='text-xs text-muted-foreground'>
                            按录制相对路径创建远端目录，并上传视频及对应弹幕文件。
                          </p>
                        </div>
                        <div className='grid gap-4 md:grid-cols-2'>
                          <Field label='端点' htmlFor='setting-webdav-endpoint'>
                            <Input
                              id='setting-webdav-endpoint'
                              type='url'
                              value={form.webDavUpload.endpoint}
                              placeholder='https://dav.example.com'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  webDavUpload: {
                                    ...prev.webDavUpload,
                                    endpoint: event.target.value
                                  }
                                }))
                              }
                            />
                          </Field>
                          <Field label='基础路径' htmlFor='setting-webdav-basepath'>
                            <Input
                              id='setting-webdav-basepath'
                              value={form.webDavUpload.basePath}
                              placeholder='/live-recorder'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  webDavUpload: {
                                    ...prev.webDavUpload,
                                    basePath: event.target.value
                                  }
                                }))
                              }
                            />
                          </Field>
                          <Field label='用户名' htmlFor='setting-webdav-username'>
                            <Input
                              id='setting-webdav-username'
                              value={form.webDavUpload.username}
                              autoComplete='off'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  webDavUpload: {
                                    ...prev.webDavUpload,
                                    username: event.target.value
                                  }
                                }))
                              }
                            />
                          </Field>
                          <Field label='密码' htmlFor='setting-webdav-password'>
                            <PasswordInput
                              id='setting-webdav-password'
                              value={form.webDavUpload.password}
                              autoComplete='new-password'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  webDavUpload: {
                                    ...prev.webDavUpload,
                                    password: event.target.value
                                  }
                                }))
                              }
                            />
                          </Field>
                        </div>
                      </section>
                    )}

                    {form.enableFileUpload && form.uploadTarget === 2 && (
                      <section className='grid gap-4 rounded-xl border bg-muted/30 p-4'>
                        <div className='space-y-1 border-b pb-3'>
                          <h4 className='text-sm font-semibold'>S3 目标</h4>
                          <p className='text-xs text-muted-foreground'>
                            支持兼容对象存储服务的自定义端点、存储桶、区域和前缀。
                          </p>
                        </div>
                        <div className='grid gap-4 md:grid-cols-2'>
                          <Field label='端点' htmlFor='setting-s3-endpoint'>
                            <Input
                              id='setting-s3-endpoint'
                              type='url'
                              value={form.s3Upload.endpoint}
                              placeholder='https://s3.example.com'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  s3Upload: { ...prev.s3Upload, endpoint: event.target.value }
                                }))
                              }
                            />
                          </Field>
                          <Field label='存储桶' htmlFor='setting-s3-bucket'>
                            <Input
                              id='setting-s3-bucket'
                              value={form.s3Upload.bucket}
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  s3Upload: { ...prev.s3Upload, bucket: event.target.value }
                                }))
                              }
                            />
                          </Field>
                          <Field label='区域' htmlFor='setting-s3-region'>
                            <Input
                              id='setting-s3-region'
                              value={form.s3Upload.region}
                              placeholder='auto / us-east-1'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  s3Upload: { ...prev.s3Upload, region: event.target.value }
                                }))
                              }
                            />
                          </Field>
                          <Field label='前缀' htmlFor='setting-s3-prefix'>
                            <Input
                              id='setting-s3-prefix'
                              value={form.s3Upload.prefix}
                              placeholder='live-recorder/'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  s3Upload: { ...prev.s3Upload, prefix: event.target.value }
                                }))
                              }
                            />
                          </Field>
                          <Field label='访问密钥' htmlFor='setting-s3-access-key'>
                            <Input
                              id='setting-s3-access-key'
                              value={form.s3Upload.accessKey}
                              autoComplete='off'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  s3Upload: { ...prev.s3Upload, accessKey: event.target.value }
                                }))
                              }
                            />
                          </Field>
                          <Field label='秘密密钥' htmlFor='setting-s3-secret-key'>
                            <PasswordInput
                              id='setting-s3-secret-key'
                              value={form.s3Upload.secretKey}
                              autoComplete='new-password'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  s3Upload: { ...prev.s3Upload, secretKey: event.target.value }
                                }))
                              }
                            />
                          </Field>
                          <SwitchField
                            label='强制路径样式'
                            checked={form.s3Upload.forcePathStyle}
                            onCheckedChange={(checked) =>
                              setForm((prev) => ({
                                ...prev,
                                s3Upload: { ...prev.s3Upload, forcePathStyle: checked }
                              }))
                            }
                            className='md:col-span-2 md:max-w-xs'
                          />
                        </div>
                      </section>
                    )}

                    {form.enableFileUpload && form.uploadTarget === 3 && (
                      <section className='grid gap-4 rounded-xl border bg-muted/30 p-4'>
                        <div className='flex flex-col gap-3 border-b pb-3 sm:flex-row sm:items-start sm:justify-between'>
                          <div className='space-y-1'>
                            <h4 className='text-sm font-semibold'>OpenList 服务端复制</h4>
                            <p className='text-xs leading-relaxed text-muted-foreground'>
                              源目录应是 OpenList 可见的本地录制挂载，目标目录是归档根目录。系统由
                              OpenList 在服务端复制，避免大文件经 Live Recorder 中转。
                            </p>
                          </div>
                          <div className='flex shrink-0 items-center gap-2'>
                            <Button
                              size='sm'
                              variant='outline'
                              disabled={testingOpenList}
                              onClick={() => void testOpenListConnection()}
                            >
                              {testingOpenList ? (
                                <Loader2 className='size-3.5 animate-spin' />
                              ) : (
                                <Plug className='size-3.5' />
                              )}
                              测试连接
                            </Button>
                            {testingOpenList && (
                              <Button
                                size='sm'
                                variant='ghost'
                                onClick={cancelTestOpenList}
                              >
                                取消
                              </Button>
                            )}
                          </div>
                        </div>

                        {openListTestResult && (
                          <TestResultBox
                            tone={openListTestResult.success ? 'success' : 'warning'}
                            title={`${openListTestResult.success ? '配置可用' : '配置异常'} · ${openListTestResult.message}`}
                          >
                            {openListTestResult.sourcePath && (
                              <div className='flex flex-wrap items-center gap-2 text-xs'>
                                <span
                                  className={cn(
                                    'rounded-md border px-1.5 py-0.5 font-medium',
                                    openListTestResult.sourcePath.success
                                      ? 'border-emerald-500/30 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300'
                                      : 'border-destructive/30 bg-destructive/10 text-destructive'
                                  )}
                                >
                                  源目录
                                </span>
                                <code className='break-all text-foreground'>
                                  {openListTestResult.sourcePath.path}
                                </code>
                                <span>{openListTestResult.sourcePath.message}</span>
                              </div>
                            )}
                            {openListTestResult.destinationPath && (
                              <div className='flex flex-wrap items-center gap-2 text-xs'>
                                <span
                                  className={cn(
                                    'rounded-md border px-1.5 py-0.5 font-medium',
                                    openListTestResult.destinationPath.success
                                      ? 'border-emerald-500/30 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300'
                                      : 'border-destructive/30 bg-destructive/10 text-destructive'
                                  )}
                                >
                                  目标目录
                                </span>
                                <code className='break-all text-foreground'>
                                  {openListTestResult.destinationPath.path}
                                </code>
                                <span>{openListTestResult.destinationPath.message}</span>
                              </div>
                            )}
                          </TestResultBox>
                        )}

                        <div className='grid gap-4 md:grid-cols-2'>
                          <Field
                            label='OpenList 地址'
                            htmlFor='setting-openlist-baseurl'
                            className='md:col-span-2'
                          >
                            <Input
                              id='setting-openlist-baseurl'
                              type='url'
                              value={form.openListUpload.baseUrl}
                              placeholder='https://openlist.example.com'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  openListUpload: {
                                    ...prev.openListUpload,
                                    baseUrl: event.target.value
                                  }
                                }))
                              }
                            />
                          </Field>
                          <Field label='用户名' htmlFor='setting-openlist-username'>
                            <Input
                              id='setting-openlist-username'
                              value={form.openListUpload.username}
                              autoComplete='off'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  openListUpload: {
                                    ...prev.openListUpload,
                                    username: event.target.value
                                  }
                                }))
                              }
                            />
                          </Field>
                          <Field label='密码' htmlFor='setting-openlist-password'>
                            <PasswordInput
                              id='setting-openlist-password'
                              value={form.openListUpload.password}
                              autoComplete='new-password'
                              onChange={(event) =>
                                setForm((prev) => ({
                                  ...prev,
                                  openListUpload: {
                                    ...prev.openListUpload,
                                    password: event.target.value
                                  }
                                }))
                              }
                            />
                          </Field>
                          <Field label='源挂载根目录' htmlFor='setting-openlist-source'>
                            <div className='flex gap-2'>
                              <Input
                                id='setting-openlist-source'
                                readOnly
                                value={form.openListUpload.sourcePath}
                                placeholder='从 OpenList 现有目录中选择'
                              />
                              <Button
                                variant='outline'
                                className='shrink-0'
                                onClick={() => void openOpenListDirectoryPicker('source')}
                              >
                                <FolderOpen className='size-4' />
                                选择
                              </Button>
                            </div>
                          </Field>
                          <Field label='目标归档根目录' htmlFor='setting-openlist-destination'>
                            <div className='flex gap-2'>
                              <Input
                                id='setting-openlist-destination'
                                readOnly
                                value={form.openListUpload.destinationPath}
                                placeholder='从 OpenList 现有目录中选择'
                              />
                              <Button
                                variant='outline'
                                className='shrink-0'
                                onClick={() => void openOpenListDirectoryPicker('destination')}
                              >
                                <FolderOpen className='size-4' />
                                选择
                              </Button>
                            </div>
                          </Field>
                        </div>
                      </section>
                    )}
                  </CardContent>
                </Card>
              </TabsContent>
              {/* AUTOMATION_TAB */}
              <TabsContent value='automation' className='grid gap-4'>
                <Card className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <Terminal className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>事件脚本</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>在开播、下播与分片完成时执行本地脚本。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='space-y-5 p-4 sm:p-6'>
                    <div className='grid gap-4 sm:grid-cols-2 lg:grid-cols-4'>
                      <SwitchField
                        label='启用事件脚本'
                        checked={form.enableEventScripts}
                        onCheckedChange={(checked) => updateForm({ enableEventScripts: checked })}
                      />
                      <Field label='脚本超时（秒）' htmlFor='setting-script-timeout'>
                        <NumberInput
                          id='setting-script-timeout'
                          value={form.eventScriptTimeoutSeconds}
                          min={1}
                          max={3600}
                          disabled={!form.enableEventScripts}
                          onChange={(value) => updateForm({ eventScriptTimeoutSeconds: value })}
                        />
                      </Field>
                      <Field label='重试次数' htmlFor='setting-script-retries'>
                        <NumberInput
                          id='setting-script-retries'
                          value={form.eventScriptRetryAttempts}
                          min={0}
                          max={20}
                          disabled={!form.enableEventScripts}
                          onChange={(value) => updateForm({ eventScriptRetryAttempts: value })}
                        />
                      </Field>
                      <Field label='重试间隔（秒）' htmlFor='setting-script-retry-delay'>
                        <NumberInput
                          id='setting-script-retry-delay'
                          value={form.eventScriptRetryDelaySeconds}
                          min={0}
                          max={3600}
                          disabled={!form.enableEventScripts}
                          onChange={(value) => updateForm({ eventScriptRetryDelaySeconds: value })}
                        />
                      </Field>
                    </div>

                    <div className='grid gap-4'>
                      {renderScriptSection('live_started', '开播', '当直播间首次进入开播状态时触发。', {
                        enabled: form.enableLiveStartedScript,
                        onEnabledChange: (checked) => updateForm({ enableLiveStartedScript: checked }),
                        mode: form.liveStartedScriptMode,
                        onModeChange: (mode) => updateForm({ liveStartedScriptMode: mode }),
                        path: form.liveStartedScriptPath,
                        onPathChange: (path) => updateForm({ liveStartedScriptPath: path }),
                        content: form.liveStartedScriptContent,
                        onContentChange: (content) =>
                          updateForm({ liveStartedScriptContent: content }),
                        pathPlaceholder: '/app/scripts/live-started.sh',
                        contentPlaceholder: 'echo "started: $LIVE_RECORDER_ROOM_ID"'
                      })}

                      {renderScriptSection('live_ended', '下播', '当直播间从开播状态回到离线状态时触发。', {
                        enabled: form.enableLiveEndedScript,
                        onEnabledChange: (checked) => updateForm({ enableLiveEndedScript: checked }),
                        mode: form.liveEndedScriptMode,
                        onModeChange: (mode) => updateForm({ liveEndedScriptMode: mode }),
                        path: form.liveEndedScriptPath,
                        onPathChange: (path) => updateForm({ liveEndedScriptPath: path }),
                        content: form.liveEndedScriptContent,
                        onContentChange: (content) =>
                          updateForm({ liveEndedScriptContent: content }),
                        pathPlaceholder: '/app/scripts/live-ended.sh',
                        contentPlaceholder: 'echo "ended: $LIVE_RECORDER_ROOM_ID"'
                      })}

                      {renderScriptSection(
                        'segment_completed',
                        '分片完成',
                        '当 MP4 转码完成且分片状态变为已完成时触发。',
                        {
                          enabled: form.enableSegmentCompletedScript,
                          onEnabledChange: (checked) =>
                            updateForm({ enableSegmentCompletedScript: checked }),
                          mode: form.segmentCompletedScriptMode,
                          onModeChange: (mode) => updateForm({ segmentCompletedScriptMode: mode }),
                          path: form.segmentCompletedScriptPath,
                          onPathChange: (path) => updateForm({ segmentCompletedScriptPath: path }),
                          content: form.segmentCompletedScriptContent,
                          onContentChange: (content) =>
                            updateForm({ segmentCompletedScriptContent: content }),
                          pathPlaceholder: '/app/scripts/segment-completed.sh',
                          contentPlaceholder:
                            'printf "segment completed: %s\\n" "$LIVE_RECORDER_SEGMENT_FILE_PATH" > "$LIVE_RECORDER_SCRIPT_LOG_PATH"',
                          rows: 8,
                          extra:
                            form.enableFileUpload &&
                            form.enableAutoUpload &&
                            form.enableSegmentCompletedScript ? (
                              <Alert variant='warning'>
                                <AlertTriangle />
                                <AlertTitle>
                                  内置自动上传会独立执行，请勿在脚本中重复实现上传。
                                </AlertTitle>
                              </Alert>
                            ) : null
                        }
                      )}
                    </div>
                  </CardContent>
                </Card>
              </TabsContent>
              {/* NOTIFICATIONS_TAB */}
              <TabsContent value='notifications' className='grid gap-4'>
                <div className='flex w-full items-center gap-1 rounded-lg border bg-card p-1 shadow-xs sm:w-fit'>
                  {([
                    {
                      value: 'webhook' as const,
                      label: 'Webhook 通知',
                      icon: Webhook,
                      enabled: form.enableWebhookNotification
                    },
                    {
                      value: 'email' as const,
                      label: '邮件通知',
                      icon: Mail,
                      enabled: form.enableEmailNotification
                    }
                  ]).map((item) => (
                    <button
                      key={item.value}
                      type='button'
                      aria-pressed={notificationChannel === item.value}
                      onClick={() => setNotificationChannel(item.value)}
                      className={cn(
                        'inline-flex h-8 flex-1 items-center justify-center gap-2 rounded-md px-3 text-sm font-medium transition-colors sm:flex-none',
                        notificationChannel === item.value
                          ? 'bg-primary text-primary-foreground shadow-xs'
                          : 'text-muted-foreground hover:bg-muted hover:text-foreground'
                      )}
                    >
                      <item.icon className='size-4' />
                      <span>{item.label}</span>
                      {item.enabled && (
                        <Tooltip>
                          <TooltipTrigger asChild>
                            <span
                              className={cn(
                                'size-1.5 shrink-0 rounded-full',
                                notificationChannel === item.value
                                  ? 'bg-emerald-400'
                                  : 'bg-emerald-500'
                              )}
                              aria-label={`${item.label}已启用`}
                            />
                          </TooltipTrigger>
                          <TooltipContent>已启用</TooltipContent>
                        </Tooltip>
                      )}
                    </button>
                  ))}
                </div>
                {notificationChannel === 'webhook' && (
                <Card className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <Webhook className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>Webhook 通知</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>将录制事件以 HTTP 请求推送到外部服务。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='space-y-5 p-4 sm:p-6'>
                    <div className='grid gap-4 sm:grid-cols-2 lg:grid-cols-4'>
                      <SwitchField
                        label='启用 Webhook'
                        checked={form.enableWebhookNotification}
                        onCheckedChange={(checked) =>
                          updateForm({ enableWebhookNotification: checked })
                        }
                      />
                      <SwitchField
                        label='开播通知'
                        checked={form.notifyWebhookOnLiveStarted}
                        disabled={!form.enableWebhookNotification}
                        onCheckedChange={(checked) =>
                          updateForm({ notifyWebhookOnLiveStarted: checked })
                        }
                      />
                      <SwitchField
                        label='异常通知'
                        checked={form.notifyWebhookOnException}
                        disabled={!form.enableWebhookNotification}
                        onCheckedChange={(checked) =>
                          updateForm({ notifyWebhookOnException: checked })
                        }
                      />
                      <Field label='超时（秒）' htmlFor='setting-webhook-timeout'>
                        <NumberInput
                          id='setting-webhook-timeout'
                          value={form.webhookTimeoutSeconds}
                          min={1}
                          max={300}
                          disabled={!form.enableWebhookNotification}
                          onChange={(value) => updateForm({ webhookTimeoutSeconds: value })}
                        />
                      </Field>
                    </div>

                    <Field label='Webhook URL' htmlFor='setting-webhook-url'>
                      <Input
                        id='setting-webhook-url'
                        type='url'
                        value={form.webhookUrl}
                        disabled={!form.enableWebhookNotification}
                        placeholder='https://example.com/live-recorder/webhook'
                        onChange={(event) => updateForm({ webhookUrl: event.target.value })}
                      />
                    </Field>

                    <Field label='自定义请求头' htmlFor='setting-webhook-headers'>
                      <Textarea
                        id='setting-webhook-headers'
                        rows={4}
                        value={form.webhookHeaders}
                        disabled={!form.enableWebhookNotification}
                        placeholder={'Authorization: Bearer xxx\nX-Signature: your-signature'}
                        className='font-mono text-xs'
                        onChange={(event) => updateForm({ webhookHeaders: event.target.value })}
                      />
                    </Field>

                    <Field label='自定义 JSON Body 模板' htmlFor='setting-webhook-body'>
                      <Textarea
                        id='setting-webhook-body'
                        rows={8}
                        value={form.webhookBodyTemplate}
                        disabled={!form.enableWebhookNotification}
                        placeholder={
                          '{\n  "event": "{{eventType}}",\n  "summary": "{{summary}}",\n  "roomId": "{{liveRoom.roomId}}",\n  "eventScriptOutput": "{{eventScriptOutput}}"\n}'
                        }
                        className='font-mono text-xs'
                        onChange={(event) =>
                          updateForm({ webhookBodyTemplate: event.target.value })
                        }
                      />
                    </Field>

                    <div className='grid min-w-0 gap-2'>
                      <div className='text-xs font-medium text-muted-foreground'>
                        Webhook 变量（点击复制）
                      </div>
                      <TokenChipGroups groups={WEBHOOK_TEMPLATE_TOKEN_GROUPS} />
                      <p className='text-[11px] leading-relaxed text-muted-foreground'>
                        时间拆分变量均为北京时间（UTC+8）；头像与封面为平台原始链接（抖音/B站/虎牙/斗鱼/Twitch 同时提供，其余平台优先提供封面，无值时为空）。
                      </p>
                    </div>

                    <div className='flex flex-wrap items-center justify-end gap-2'>
                      <HintTooltip
                        content={
                          !canSendTestWebhook ? '请先填写 Webhook URL 后再测试' : undefined
                        }
                      >
                        <Button
                          size='sm'
                          variant='outline'
                          disabled={testingWebhook || !canSendTestWebhook}
                          onClick={() => void testWebhook()}
                        >
                          {testingWebhook ? (
                            <Loader2 className='size-3.5 animate-spin' />
                          ) : (
                            <Send className='size-3.5' />
                          )}
                          测试 Webhook
                        </Button>
                      </HintTooltip>
                      {testingWebhook && (
                        <Button size='sm' variant='ghost' onClick={cancelTestWebhook}>
                          取消
                        </Button>
                      )}
                    </div>

                    {webhookTestResult && (
                      <TestResultBox
                        tone={webhookTestResult.success ? 'success' : 'warning'}
                        title={webhookTestResult.message}
                      >
                        {webhookTestResult.detail && (
                          <div className='text-xs break-words whitespace-pre-wrap'>
                            {webhookTestResult.detail}
                          </div>
                        )}
                      </TestResultBox>
                    )}
                  </CardContent>
                </Card>
                )}

                {notificationChannel === 'email' && (
                <Card className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <Mail className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>邮件通知</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>通过 SMTP 发送开播通知与异常通知。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='space-y-5 p-4 sm:p-6'>
                    <div className='grid gap-4 sm:grid-cols-2 lg:grid-cols-4'>
                      <SwitchField
                        label='启用邮件通知'
                        checked={form.enableEmailNotification}
                        onCheckedChange={(checked) =>
                          updateForm({ enableEmailNotification: checked })
                        }
                      />
                      <SwitchField
                        label='启用 SSL'
                        checked={form.emailUseSsl}
                        disabled={!form.enableEmailNotification}
                        onCheckedChange={(checked) => updateForm({ emailUseSsl: checked })}
                      />
                      <SwitchField
                        label='开播通知'
                        checked={form.notifyOnLiveStarted}
                        disabled={!form.enableEmailNotification}
                        onCheckedChange={(checked) => updateForm({ notifyOnLiveStarted: checked })}
                      />
                      <SwitchField
                        label='异常通知'
                        checked={form.notifyOnException}
                        disabled={!form.enableEmailNotification}
                        onCheckedChange={(checked) => updateForm({ notifyOnException: checked })}
                      />
                    </div>

                    <div className='grid gap-4 md:grid-cols-3'>
                      <Field label='SMTP 主机' htmlFor='setting-smtp-host'>
                        <Input
                          id='setting-smtp-host'
                          value={form.emailSmtpHost}
                          disabled={!form.enableEmailNotification}
                          placeholder='smtp.example.com'
                          onChange={(event) => updateForm({ emailSmtpHost: event.target.value })}
                        />
                      </Field>
                      <Field label='SMTP 端口' htmlFor='setting-smtp-port'>
                        <NumberInput
                          id='setting-smtp-port'
                          value={form.emailSmtpPort}
                          min={1}
                          max={65535}
                          disabled={!form.enableEmailNotification}
                          onChange={(value) => updateForm({ emailSmtpPort: value })}
                        />
                      </Field>
                      <Field label='发件人名称' htmlFor='setting-from-name'>
                        <Input
                          id='setting-from-name'
                          value={form.emailFromDisplayName}
                          disabled={!form.enableEmailNotification}
                          onChange={(event) =>
                            updateForm({ emailFromDisplayName: event.target.value })
                          }
                        />
                      </Field>
                      <Field label='SMTP 用户名' htmlFor='setting-smtp-username'>
                        <Input
                          id='setting-smtp-username'
                          value={form.emailUsername}
                          disabled={!form.enableEmailNotification}
                          autoComplete='off'
                          onChange={(event) => updateForm({ emailUsername: event.target.value })}
                        />
                      </Field>
                      <Field label='SMTP 密码' htmlFor='setting-smtp-password'>
                        <PasswordInput
                          id='setting-smtp-password'
                          value={form.emailPassword}
                          disabled={!form.enableEmailNotification}
                          autoComplete='new-password'
                          onChange={(event) => updateForm({ emailPassword: event.target.value })}
                        />
                      </Field>
                      <Field label='发件地址' htmlFor='setting-from-address'>
                        <Input
                          id='setting-from-address'
                          type='email'
                          value={form.emailFromAddress}
                          disabled={!form.enableEmailNotification}
                          placeholder='noreply@example.com'
                          onChange={(event) =>
                            updateForm({ emailFromAddress: event.target.value })
                          }
                        />
                      </Field>
                    </div>

                    <Field label='收件人列表' htmlFor='setting-to-addresses'>
                      <Textarea
                        id='setting-to-addresses'
                        rows={3}
                        value={form.emailToAddresses}
                        disabled={!form.enableEmailNotification}
                        placeholder='多个地址可用逗号、分号或换行分隔'
                        onChange={(event) => updateForm({ emailToAddresses: event.target.value })}
                      />
                    </Field>

                    <Collapsible
                      open={emailTemplatesOpen}
                      onOpenChange={setEmailTemplatesOpen}
                      className='overflow-hidden rounded-xl border bg-muted/20'
                    >
                      <CollapsibleTrigger asChild>
                        <button
                          type='button'
                          className='flex w-full items-center justify-between gap-3 px-4 py-3 text-left transition-colors hover:bg-muted/40'
                        >
                          <div className='min-w-0 space-y-0.5'>
                            <div className='flex flex-wrap items-center gap-2 text-sm font-medium'>
                              <span>邮件内容模板</span>
                              <span className='rounded-md border bg-background px-1.5 py-0.5 text-xs font-normal text-muted-foreground'>
                                可选自定义
                              </span>
                            </div>
                            <p className='text-xs text-muted-foreground'>
                              开播通知与异常通知已内置默认 HTML 模板，需要自定义样式或字段时展开编辑。
                            </p>
                          </div>
                          <ChevronDown
                            className={cn(
                              'size-4 shrink-0 text-muted-foreground transition-transform',
                              emailTemplatesOpen && 'rotate-180'
                            )}
                          />
                        </button>
                      </CollapsibleTrigger>
                      <CollapsibleContent className='CollapsibleContent'>
                        <div className='space-y-4 border-t p-4'>
                          <section className='grid gap-4 rounded-xl border bg-background p-4'>
                            <div className='space-y-1 border-b pb-3'>
                              <h4 className='text-sm font-semibold'>开播通知模板</h4>
                              <p className='text-xs text-muted-foreground'>
                                主题使用纯文本，正文支持 HTML 和事件脚本输出占位符。
                              </p>
                            </div>
                            <Field label='主题模板' htmlFor='setting-started-subject'>
                              <Input
                                id='setting-started-subject'
                                value={form.emailLiveStartedSubjectTemplate}
                                disabled={!form.enableEmailNotification}
                                onChange={(event) =>
                                  updateForm({
                                    emailLiveStartedSubjectTemplate: event.target.value
                                  })
                                }
                              />
                            </Field>
                            <Field label='HTML 正文模板' htmlFor='setting-started-body'>
                              <Textarea
                                id='setting-started-body'
                                rows={8}
                                value={form.emailLiveStartedBodyTemplateHtml}
                                disabled={!form.enableEmailNotification}
                                className='font-mono text-xs'
                                onChange={(event) =>
                                  updateForm({
                                    emailLiveStartedBodyTemplateHtml: event.target.value
                                  })
                                }
                              />
                            </Field>
                          </section>

                          <section className='grid gap-4 rounded-xl border bg-background p-4'>
                            <div className='space-y-1 border-b pb-3'>
                              <h4 className='text-sm font-semibold'>异常通知模板</h4>
                              <p className='text-xs text-muted-foreground'>
                                异常邮件可在 HTML 正文中插入来源、摘要、详情、任务上下文和脚本输出。
                              </p>
                            </div>
                            <Field label='主题模板' htmlFor='setting-exception-subject'>
                              <Input
                                id='setting-exception-subject'
                                value={form.emailExceptionSubjectTemplate}
                                disabled={!form.enableEmailNotification}
                                onChange={(event) =>
                                  updateForm({
                                    emailExceptionSubjectTemplate: event.target.value
                                  })
                                }
                              />
                            </Field>
                            <Field label='HTML 正文模板' htmlFor='setting-exception-body'>
                              <Textarea
                                id='setting-exception-body'
                                rows={10}
                                value={form.emailExceptionBodyTemplateHtml}
                                disabled={!form.enableEmailNotification}
                                className='font-mono text-xs'
                                onChange={(event) =>
                                  updateForm({
                                    emailExceptionBodyTemplateHtml: event.target.value
                                  })
                                }
                              />
                            </Field>
                          </section>

                          <div className='grid min-w-0 gap-2'>
                            <div className='text-xs font-medium text-muted-foreground'>
                              可用占位符（点击复制）
                            </div>
                            <TokenChipGroups groups={EMAIL_TEMPLATE_TOKEN_GROUPS} />
                            <p className='text-[11px] leading-relaxed text-muted-foreground'>
                              时间拆分变量均为北京时间（UTC+8）；头像与封面为平台原始链接（抖音/B站/虎牙/斗鱼/Twitch 同时提供，其余平台优先提供封面，无值时为空）。
                            </p>
                          </div>
                        </div>
                      </CollapsibleContent>
                    </Collapsible>

                    <div className='flex flex-wrap items-center justify-end gap-2'>
                      <HintTooltip
                        content={
                          !canSendTestEmail
                            ? '请先填写 SMTP 主机、发件地址与收件人列表后再测试'
                            : undefined
                        }
                      >
                        <Button
                          size='sm'
                          variant='outline'
                          disabled={testingEmail || !canSendTestEmail}
                          onClick={() => void sendTestEmail()}
                        >
                          {testingEmail ? (
                            <Loader2 className='size-3.5 animate-spin' />
                          ) : (
                            <Send className='size-3.5' />
                          )}
                          测试邮件
                        </Button>
                      </HintTooltip>
                      {testingEmail && (
                        <Button size='sm' variant='ghost' onClick={cancelTestEmail}>
                          取消
                        </Button>
                      )}
                    </div>
                  </CardContent>
                </Card>
                )}
              </TabsContent>
              {/* ACCOUNT_TAB */}
              <TabsContent value='account' className='grid gap-4'>
                <Card id='security' className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <ShieldCheck className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>账号安全</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>修改当前登录账户的登录密码。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='p-4 sm:p-6'>
                    <form
                      onSubmit={(event) => {
                        event.preventDefault()
                        void changePassword()
                      }}
                      className='grid max-w-[480px] gap-4'
                    >
                      <Field label='当前密码' htmlFor='setting-current-password'>
                        <PasswordInput
                          id='setting-current-password'
                          value={pwdForm.currentPassword}
                          autoComplete='current-password'
                          onChange={(event) =>
                            setPwdForm((prev) => ({
                              ...prev,
                              currentPassword: event.target.value
                            }))
                          }
                        />
                      </Field>
                      <Field label='新密码' htmlFor='setting-new-password' hint='至少 6 位字符'>
                        <PasswordInput
                          id='setting-new-password'
                          value={pwdForm.newPassword}
                          autoComplete='new-password'
                          onChange={(event) =>
                            setPwdForm((prev) => ({ ...prev, newPassword: event.target.value }))
                          }
                        />
                      </Field>
                      <Field label='确认新密码' htmlFor='setting-confirm-password'>
                        <PasswordInput
                          id='setting-confirm-password'
                          value={pwdForm.confirmPassword}
                          autoComplete='new-password'
                          onChange={(event) =>
                            setPwdForm((prev) => ({
                              ...prev,
                              confirmPassword: event.target.value
                            }))
                          }
                        />
                      </Field>
                      {pwdError && (
                        <Alert variant='destructive'>
                          <AlertCircle />
                          <AlertTitle>{pwdError}</AlertTitle>
                        </Alert>
                      )}
                      <div>
                        <Button type='submit' disabled={changingPassword}>
                          {changingPassword && <Loader2 className='size-4 animate-spin' />}
                          {changingPassword ? '修改中…' : '修改密码'}
                        </Button>
                      </div>
                    </form>
                  </CardContent>
                </Card>
              </TabsContent>

              {/* SSO_TAB */}
              <TabsContent value='sso' className='grid gap-4'>
                <Card id='sso' className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <KeyRound className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>OAuth2 / OIDC 单点登录</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>接入外部身份提供商，统一账号与权限。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='space-y-5 p-4 sm:p-6'>
                    {ssoLoading && (
                      <div className='grid gap-2'>
                        <Skeleton className='h-9 w-full rounded-lg' />
                        <Skeleton className='h-9 w-full rounded-lg' />
                      </div>
                    )}
                    {ssoError && (
                      <LoadErrorAlert
                        message={ssoError}
                        onRetry={() => void loadSsoSettings()}
                        retrying={ssoLoading}
                      />
                    )}
                    {!ssoSettings.enabled && !ssoSettings.allowLocalPasswordLogin && (
                      <Alert variant='destructive'>
                        <AlertCircle />
                        <AlertTitle>登录方式不可全部关闭</AlertTitle>
                        <AlertDescription>
                          未启用单点登录时，必须保留本地账号密码登录，否则保存后将无法进入控制台。
                        </AlertDescription>
                      </Alert>
                    )}
                    {ssoSettings.enabled && ssoSettings.allowedGroups.length === 0 && (
                      <Alert variant='warning'>
                        <AlertTriangle />
                        <AlertTitle>尚未配置允许的用户组</AlertTitle>
                        <AlertDescription>
                          当前任何人都无法通过单点登录进入，请至少添加一个组名。
                        </AlertDescription>
                      </Alert>
                    )}

                    <div className='grid gap-4 md:grid-cols-2'>
                      <SwitchField
                        label='启用单点登录'
                        checked={ssoSettings.enabled}
                        onCheckedChange={(checked) =>
                          setSsoSettings((prev) => ({ ...prev, enabled: checked }))
                        }
                        className='md:col-span-2 md:max-w-xs'
                      />
                      <Field label='登录按钮名称' htmlFor='setting-sso-display-name'>
                        <Input
                          id='setting-sso-display-name'
                          value={ssoSettings.displayName}
                          disabled={!ssoSettings.enabled}
                          placeholder='例如 Keycloak / 企业 SSO'
                          onChange={(event) =>
                            setSsoSettings((prev) => ({
                              ...prev,
                              displayName: event.target.value
                            }))
                          }
                        />
                      </Field>
                      <Field label='Authority（OIDC 发行方）' htmlFor='setting-sso-authority'>
                        <Input
                          id='setting-sso-authority'
                          type='url'
                          value={ssoSettings.authority}
                          disabled={!ssoSettings.enabled}
                          placeholder='https://sso.example.com/realms/main'
                          onChange={(event) =>
                            setSsoSettings((prev) => ({ ...prev, authority: event.target.value }))
                          }
                        />
                      </Field>
                      <Field label='Client ID' htmlFor='setting-sso-client-id'>
                        <Input
                          id='setting-sso-client-id'
                          value={ssoSettings.clientId}
                          disabled={!ssoSettings.enabled}
                          autoComplete='off'
                          onChange={(event) =>
                            setSsoSettings((prev) => ({ ...prev, clientId: event.target.value }))
                          }
                        />
                      </Field>
                      <Field label='Client Secret' htmlFor='setting-sso-client-secret'>
                        <PasswordInput
                          id='setting-sso-client-secret'
                          value={ssoSettings.clientSecret}
                          disabled={!ssoSettings.enabled}
                          autoComplete='new-password'
                          placeholder='留空保持不变'
                          onChange={(event) =>
                            setSsoSettings((prev) => ({
                              ...prev,
                              clientSecret: event.target.value
                            }))
                          }
                        />
                      </Field>
                      <Field label='Scopes' htmlFor='setting-sso-scopes'>
                        <Input
                          id='setting-sso-scopes'
                          value={ssoSettings.scopes}
                          disabled={!ssoSettings.enabled}
                          placeholder='openid profile email'
                          onChange={(event) =>
                            setSsoSettings((prev) => ({ ...prev, scopes: event.target.value }))
                          }
                        />
                      </Field>
                      <Field
                        label='组声明（多个用逗号分隔，支持点号嵌套）'
                        htmlFor='setting-sso-groups-claim'
                      >
                        <Input
                          id='setting-sso-groups-claim'
                          value={ssoSettings.groupsClaim}
                          disabled={!ssoSettings.enabled}
                          placeholder='groups,roles,realm_access.roles'
                          onChange={(event) =>
                            setSsoSettings((prev) => ({
                              ...prev,
                              groupsClaim: event.target.value
                            }))
                          }
                        />
                      </Field>
                    </div>

                    <Field label='允许登录的组名'>
                      <div
                        className={cn(
                          'flex flex-wrap items-center gap-2 rounded-lg border p-2',
                          !ssoSettings.enabled && 'opacity-60'
                        )}
                      >
                        {ssoSettings.allowedGroups.map((group) => (
                          <span
                            key={group}
                            className='inline-flex items-center gap-1 rounded-md border bg-muted/60 px-2 py-1 text-xs'
                          >
                            {group}
                            <Tooltip>
                              <TooltipTrigger asChild>
                                <button
                                  type='button'
                                  disabled={!ssoSettings.enabled}
                                  className='inline-flex size-4 items-center justify-center rounded-sm text-muted-foreground transition-colors hover:bg-destructive/10 hover:text-destructive disabled:pointer-events-none'
                                  aria-label={`移除 ${group}`}
                                  onClick={() => removeSsoGroup(group)}
                                >
                                  <X className='size-3' />
                                </button>
                              </TooltipTrigger>
                              <TooltipContent>移除组名</TooltipContent>
                            </Tooltip>
                          </span>
                        ))}
                        <Input
                          value={ssoNewGroup}
                          disabled={!ssoSettings.enabled}
                          className='h-8 min-w-[140px] flex-1 sm:w-[200px] sm:flex-none'
                          placeholder='输入组名后回车'
                          onChange={(event) => setSsoNewGroup(event.target.value)}
                          onKeyDown={(event) => {
                            if (event.key === 'Enter') {
                              event.preventDefault()
                              addSsoGroup()
                            }
                          }}
                        />
                        <Button
                          type='button'
                          size='sm'
                          variant='ghost'
                          disabled={!ssoSettings.enabled || !ssoNewGroup.trim()}
                          onClick={addSsoGroup}
                        >
                          <Plus className='size-3.5' />
                          添加
                        </Button>
                      </div>
                    </Field>

                    <Field
                      label='外部访问地址（反向代理后的地址，用于生成回调地址）'
                      htmlFor='setting-sso-external-url'
                    >
                      <Input
                        id='setting-sso-external-url'
                        type='url'
                        value={ssoSettings.externalBaseUrl}
                        disabled={!ssoSettings.enabled}
                        placeholder='https://recorder.example.com'
                        onChange={(event) =>
                          setSsoSettings((prev) => ({
                            ...prev,
                            externalBaseUrl: event.target.value
                          }))
                        }
                      />
                    </Field>

                    <div className='grid gap-4 md:grid-cols-2'>
                      <SwitchField
                        label='自动创建本地账号'
                        checked={ssoSettings.autoProvisionUsers}
                        disabled={!ssoSettings.enabled}
                        onCheckedChange={(checked) =>
                          setSsoSettings((prev) => ({ ...prev, autoProvisionUsers: checked }))
                        }
                      />
                      <SwitchField
                        label='保留本地账号密码登录'
                        checked={ssoSettings.allowLocalPasswordLogin}
                        onCheckedChange={(checked) =>
                          setSsoSettings((prev) => ({ ...prev, allowLocalPasswordLogin: checked }))
                        }
                      />
                      <SwitchField
                        label='启用设备码登录（移动端）'
                        checked={ssoSettings.deviceFlowEnabled}
                        disabled={!ssoSettings.enabled}
                        onCheckedChange={(checked) =>
                          setSsoSettings((prev) => ({ ...prev, deviceFlowEnabled: checked }))
                        }
                      />
                      <SwitchField
                        label='登录页自动跳转'
                        checked={ssoSettings.autoRedirect}
                        disabled={!ssoSettings.enabled}
                        onCheckedChange={(checked) =>
                          setSsoSettings((prev) => ({ ...prev, autoRedirect: checked }))
                        }
                      />
                      <Field label='时钟偏移容忍（秒）' htmlFor='setting-sso-clock-skew'>
                        <NumberInput
                          id='setting-sso-clock-skew'
                          value={ssoSettings.clockSkewSeconds}
                          min={0}
                          max={3600}
                          step={30}
                          disabled={!ssoSettings.enabled}
                          onChange={(value) =>
                            setSsoSettings((prev) => ({ ...prev, clockSkewSeconds: value }))
                          }
                        />
                      </Field>
                    </div>

                    {showAdvancedSettings ? (
                      <>
                        <div className='flex items-center gap-3 text-xs font-semibold text-muted-foreground'>
                          <span className='h-px flex-1 bg-border' />
                          手动端点（非标准 OIDC 提供方）
                          <span className='h-px flex-1 bg-border' />
                        </div>

                        <div className='grid gap-4 md:grid-cols-2'>
                          <Field label='Authorize URL' htmlFor='setting-sso-authorize-url'>
                            <Input
                              id='setting-sso-authorize-url'
                              type='url'
                              value={ssoSettings.authorizeUrl}
                              disabled={!ssoSettings.enabled}
                              onChange={(event) =>
                                setSsoSettings((prev) => ({
                                  ...prev,
                                  authorizeUrl: event.target.value
                                }))
                              }
                            />
                          </Field>
                          <Field label='Token URL' htmlFor='setting-sso-token-url'>
                            <Input
                              id='setting-sso-token-url'
                              type='url'
                              value={ssoSettings.tokenUrl}
                              disabled={!ssoSettings.enabled}
                              onChange={(event) =>
                                setSsoSettings((prev) => ({ ...prev, tokenUrl: event.target.value }))
                              }
                            />
                          </Field>
                          <Field label='UserInfo URL' htmlFor='setting-sso-userinfo-url'>
                            <Input
                              id='setting-sso-userinfo-url'
                              type='url'
                              value={ssoSettings.userInfoUrl}
                              disabled={!ssoSettings.enabled}
                              onChange={(event) =>
                                setSsoSettings((prev) => ({
                                  ...prev,
                                  userInfoUrl: event.target.value
                                }))
                              }
                            />
                          </Field>
                          <Field label='End Session URL' htmlFor='setting-sso-end-session-url'>
                            <Input
                              id='setting-sso-end-session-url'
                              type='url'
                              value={ssoSettings.endSessionUrl}
                              disabled={!ssoSettings.enabled}
                              onChange={(event) =>
                                setSsoSettings((prev) => ({
                                  ...prev,
                                  endSessionUrl: event.target.value
                                }))
                              }
                            />
                          </Field>
                        </div>

                        <div className='space-y-3'>
                          <div className='text-xs font-semibold text-muted-foreground'>
                            用户声明字段映射
                          </div>
                          <div className='grid gap-4 sm:grid-cols-2 lg:grid-cols-4'>
                            <Field label='用户唯一标识' htmlFor='setting-sso-subject-claim'>
                              <Input
                                id='setting-sso-subject-claim'
                                value={ssoSettings.subjectClaim}
                                disabled={!ssoSettings.enabled}
                                placeholder='sub'
                                onChange={(event) =>
                                  setSsoSettings((prev) => ({
                                    ...prev,
                                    subjectClaim: event.target.value
                                  }))
                                }
                              />
                            </Field>
                            <Field label='用户名字段' htmlFor='setting-sso-username-claim'>
                              <Input
                                id='setting-sso-username-claim'
                                value={ssoSettings.usernameClaim}
                                disabled={!ssoSettings.enabled}
                                placeholder='preferred_username'
                                onChange={(event) =>
                                  setSsoSettings((prev) => ({
                                    ...prev,
                                    usernameClaim: event.target.value
                                  }))
                                }
                              />
                            </Field>
                            <Field label='显示名称字段' htmlFor='setting-sso-displayname-claim'>
                              <Input
                                id='setting-sso-displayname-claim'
                                value={ssoSettings.displayNameClaim}
                                disabled={!ssoSettings.enabled}
                                placeholder='name'
                                onChange={(event) =>
                                  setSsoSettings((prev) => ({
                                    ...prev,
                                    displayNameClaim: event.target.value
                                  }))
                                }
                              />
                            </Field>
                            <Field label='邮箱字段' htmlFor='setting-sso-email-claim'>
                              <Input
                                id='setting-sso-email-claim'
                                value={ssoSettings.emailClaim}
                                disabled={!ssoSettings.enabled}
                                placeholder='email'
                                onChange={(event) =>
                                  setSsoSettings((prev) => ({
                                    ...prev,
                                    emailClaim: event.target.value
                                  }))
                                }
                              />
                            </Field>
                          </div>
                        </div>
                      </>
                    ) : (
                      <div className='rounded-lg border border-dashed bg-muted/20 px-3.5 py-2.5 text-xs text-muted-foreground'>
                        如需自定义非标准 OIDC 手动端点或用户声明字段映射，请开启右上角「高级设置」。
                      </div>
                    )}

                    <div className='flex flex-wrap items-center justify-end gap-2'>
                      <HintTooltip
                        content={
                          !ssoSettings.enabled
                            ? '请先启用单点登录并填写发行方地址后再测试'
                            : undefined
                        }
                      >
                        <Button
                          size='sm'
                          variant='outline'
                          disabled={ssoTesting || !ssoSettings.enabled}
                          onClick={() => void testSsoSettings()}
                        >
                          {ssoTesting ? (
                            <Loader2 className='size-3.5 animate-spin' />
                          ) : (
                            <Plug className='size-3.5' />
                          )}
                          测试连接
                        </Button>
                      </HintTooltip>
                      {ssoTesting && (
                        <Button size='sm' variant='ghost' onClick={cancelTestSso}>
                          取消
                        </Button>
                      )}
                    </div>

                    {ssoTestResult && (
                      <TestResultBox
                        tone={ssoTestResult.success ? 'success' : 'warning'}
                        title={ssoTestResult.message}
                      >
                        <div className='grid gap-1 text-xs'>
                          <div className='break-all'>Issuer：{ssoTestResult.issuer || '--'}</div>
                          <div className='break-all'>Authorize：{ssoTestResult.authorizeEndpoint || '--'}</div>
                          <div className='break-all'>Token：{ssoTestResult.tokenEndpoint || '--'}</div>
                          <div className='break-all'>UserInfo：{ssoTestResult.userInfoEndpoint || '--'}</div>
                          <div className='break-all'>回调地址：{ssoTestResult.redirectUri || '--'}</div>
                        </div>
                        {ssoTestResult.warnings.length > 0 && (
                          <ul className='mt-1 list-disc space-y-0.5 pl-5 text-xs'>
                            {ssoTestResult.warnings.map((warning) => (
                              <li key={warning}>{warning}</li>
                            ))}
                          </ul>
                        )}
                      </TestResultBox>
                    )}
                  </CardContent>
                </Card>
              </TabsContent>

              {/* PLATFORM_TAB */}
              <TabsContent value='platform' className='grid gap-4'>
                <Card className='gap-0 overflow-hidden py-0'>
                  <CardHeader className='grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-4 py-4 sm:px-5'>
                    <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
                      <Globe className='size-4' />
                    </span>
                    <div className='min-w-0'>
                      <CardTitle className='text-sm font-semibold'>平台请求设置</CardTitle>
                      <p className='mt-1 text-xs leading-relaxed text-muted-foreground'>为各直播平台单独配置代理、UA 与 Cookie。</p>
                    </div>
                  </CardHeader>
                  <CardContent className='grid gap-5 p-4 sm:p-6'>
                    <div className='flex flex-wrap gap-1.5' role='group' aria-label='选择直播平台'>
                      {platformOptionList.map((platform) => {
                        const active = platform.key === selectedPlatformKey
                        const proxyEnabled = form.platformRequestSettings[platform.key]?.proxy.enabled
                        return (
                          <button
                            key={platform.key}
                            type='button'
                            aria-pressed={active}
                            onClick={() => setSelectedPlatformKey(platform.key)}
                            className={
                              active
                                ? 'inline-flex h-8 items-center gap-1.5 rounded-lg border border-primary/40 bg-primary/10 px-3 text-xs font-medium text-primary transition-colors'
                                : 'inline-flex h-8 items-center gap-1.5 rounded-lg border bg-card px-3 text-xs font-medium text-muted-foreground transition-colors hover:bg-muted/60 hover:text-foreground'
                            }
                          >
                            <span>{platform.label}</span>
                            {proxyEnabled && (
                              <Tooltip>
                                <TooltipTrigger asChild>
                                  <span
                                    className='size-1.5 rounded-full bg-emerald-500'
                                    aria-label={`${platform.label}已启用代理`}
                                  />
                                </TooltipTrigger>
                                <TooltipContent>已启用代理</TooltipContent>
                              </Tooltip>
                            )}
                          </button>
                        )
                      })}
                    </div>
                    {platformOptionList.filter((platform) => platform.key === selectedPlatformKey).map((platform) => {
                      const current = form.platformRequestSettings[platform.key] ?? {
                        proxy: { enabled: false, proxyUrl: '' },
                        userAgent: '',
                        referer: '',
                        cookie: ''
                      }
                      return (
                        <section
                          key={platform.key}
                          className='grid gap-4 rounded-xl border bg-muted/30 p-4'
                        >
                          <div className='flex flex-wrap items-center justify-between gap-3 border-b pb-3'>
                            <h4 className='text-sm font-semibold'>{platform.label}</h4>
                            <label className='inline-flex cursor-pointer items-center gap-2 rounded-md border bg-background px-2.5 py-1 text-xs font-medium transition-colors hover:bg-accent/50'>
                              <span>启用代理</span>
                              <Switch
                                aria-label={`${platform.label} 启用代理`}
                                checked={current.proxy.enabled}
                                onCheckedChange={(checked) =>
                                  updatePlatform(platform.key, (prev) => ({
                                    ...prev,
                                    proxy: { ...prev.proxy, enabled: checked }
                                  }))
                                }
                              />
                            </label>
                          </div>
                          <div className='grid gap-4 md:grid-cols-2'>
                            <Field label='代理 URL' htmlFor={`setting-proxy-${platform.key}`}>
                              <Input
                                id={`setting-proxy-${platform.key}`}
                                type='url'
                                value={current.proxy.proxyUrl}
                                disabled={!current.proxy.enabled}
                                placeholder='http://127.0.0.1:7890'
                                className='bg-background'
                                onChange={(event) =>
                                  updatePlatform(platform.key, (prev) => ({
                                    ...prev,
                                    proxy: { ...prev.proxy, proxyUrl: event.target.value }
                                  }))
                                }
                              />
                            </Field>
                            <Field label='Referer' htmlFor={`setting-referer-${platform.key}`}>
                              <Input
                                id={`setting-referer-${platform.key}`}
                                type='url'
                                value={current.referer}
                                className='bg-background'
                                onChange={(event) =>
                                  updatePlatform(platform.key, (prev) => ({
                                    ...prev,
                                    referer: event.target.value
                                  }))
                                }
                              />
                            </Field>
                            <Field
                              label='User-Agent'
                              htmlFor={`setting-user-agent-${platform.key}`}
                              className='md:col-span-2'
                            >
                              <Input
                                id={`setting-user-agent-${platform.key}`}
                                value={current.userAgent}
                                className='bg-background font-mono text-xs'
                                onChange={(event) =>
                                  updatePlatform(platform.key, (prev) => ({
                                    ...prev,
                                    userAgent: event.target.value
                                  }))
                                }
                              />
                            </Field>
                            <Field
                              label='Cookie'
                              htmlFor={`setting-cookie-${platform.key}`}
                              className='md:col-span-2'
                            >
                              <Textarea
                                id={`setting-cookie-${platform.key}`}
                                rows={3}
                                value={current.cookie}
                                placeholder='可选 Cookie'
                                className='bg-background font-mono text-xs'
                                onChange={(event) =>
                                  updatePlatform(platform.key, (prev) => ({
                                    ...prev,
                                    cookie: event.target.value
                                  }))
                                }
                              />
                            </Field>
                          </div>
                        </section>
                      )
                    })}
                  </CardContent>
                </Card>
              </TabsContent>

              <TabsContent value='api-keys' className='grid gap-4'>
                <ApiKeysSection active={activeSection === 'api-keys'} />
              </TabsContent>
            </div>
          </Tabs>
        )}

        {isDirty && (
          <div
            className='sticky bottom-3 z-30 mx-auto flex w-full max-w-2xl flex-col gap-3 rounded-2xl border bg-background/95 px-4 py-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] shadow-lg backdrop-blur sm:bottom-4 sm:flex-row sm:items-center sm:justify-between'
            role='status'
            aria-live='polite'
          >
            <div className='flex min-w-0 items-center gap-2.5'>
              <span className='relative flex size-2 shrink-0'>
                <span className='absolute inline-flex size-full animate-ping rounded-full bg-amber-400 opacity-60' />
                <span className='relative inline-flex size-2 rounded-full bg-amber-500' />
              </span>
              <div className='min-w-0'>
                <div className='truncate text-sm leading-tight font-medium'>
                  有未保存的修改
                </div>
                <div className='mt-0.5 text-xs text-muted-foreground'>
                  保存后对新开的录制与认证流程生效，按 Ctrl+S 可快速保存。
                </div>
              </div>
            </div>
            <div className='flex shrink-0 items-center gap-2'>
              <Button
                variant='outline'
                size='sm'
                className='flex-1 sm:flex-none'
                disabled={isSavingAny}
                onClick={discardSettingsChanges}
              >
                放弃修改
              </Button>
              <Button
                size='sm'
                className='flex-1 sm:flex-none'
                disabled={isSavingAny}
                onClick={() => void saveAllSettings()}
              >
                {isSavingAny ? (
                  <Loader2 className='size-4 animate-spin' />
                ) : (
                  <Save className='size-4' />
                )}
                {isSavingAny ? '保存中…' : '保存修改'}
              </Button>
            </div>
          </div>
        )}
      </div>

      <ConfirmDialog
        open={pendingDiscard}
        onOpenChange={(open) => {
          if (!open) setPendingDiscard(false)
        }}
        title='确认放弃未保存的修改？'
        desc='放弃后当前表单会恢复到最近一次加载或保存的状态。'
        confirmText='放弃修改'
        cancelBtnText='继续编辑'
        destructive
        handleConfirm={confirmDiscardChanges}
      />

      <ConfirmDialog
        open={retentionCleanupConfirmOpen}
        onOpenChange={(open) => {
          if (!open && !runningRetentionCleanup) setRetentionCleanupConfirmOpen(false)
        }}
        title='立即执行保留清理'
        desc={
          isDirty
            ? '当前有未保存的配置修改，本次清理将按已保存的保留规则执行，确认继续吗？'
            : `将按已保存的保留策略（保留 ${form.retentionDays} 天${form.retentionDeleteFiles ? '，同时删除磁盘文件' : ''}）清理过期录制，确认执行吗？`
        }
        confirmText='开始清理'
        cancelBtnText='取消'
        destructive={form.retentionDeleteFiles}
        isLoading={runningRetentionCleanup}
        handleConfirm={() => void runRetentionCleanup()}
      />

      <Dialog
        open={openListDirectoryDialogVisible}
        onOpenChange={(open) => {
          if (!open) {
            closeOpenListDirectoryDialog()
          } else {
            setOpenListDirectoryDialogVisible(true)
          }
        }}
      >
        <DialogContent className='w-[min(680px,92vw)] sm:max-w-[680px]'>
          <DialogHeader>
            <DialogTitle>{openListPickerTitle}</DialogTitle>
            <DialogDescription>从 OpenList 已有目录中选择挂载根目录或归档根目录。</DialogDescription>
          </DialogHeader>

          <div className='flex flex-wrap items-center gap-2'>
            <Button
              size='sm'
              variant='outline'
              disabled={openListCurrentDirectory === '/' || openListDirectoryLoading}
              onClick={() => void loadOpenListDirectories(openListParentDirectory)}
            >
              返回上级
            </Button>
            {openListDirectoryLoading && (
              <Button size='sm' variant='ghost' onClick={cancelOpenListDirectories}>
                取消
              </Button>
            )}
            <code className='min-w-0 flex-1 truncate rounded bg-muted px-2 py-1 text-xs'>
              {openListCurrentDirectory}
            </code>
            <span
              className={
                openListCurrentDirectoryCanWrite
                  ? 'rounded-md border border-emerald-500/30 bg-emerald-500/10 px-2 py-0.5 text-xs text-emerald-700 dark:text-emerald-300'
                  : 'rounded-md border bg-muted px-2 py-0.5 text-xs text-muted-foreground'
              }
            >
              {openListCurrentDirectoryCanWrite ? '可写' : '只读或未知'}
            </span>
          </div>

          <div className='max-h-[50vh] min-h-[180px] space-y-2 overflow-y-auto rounded-lg border p-2'>
            {openListDirectoryLoading ? (
              <div className='grid gap-2'>
                {Array.from({ length: 4 }).map((_, index) => (
                  <Skeleton key={index} className='h-11 w-full rounded-lg' />
                ))}
              </div>
            ) : openListDirectories.length === 0 ? (
              <div className='grid min-h-[160px] place-items-center text-sm text-muted-foreground'>
                当前目录没有子目录
              </div>
            ) : (
              openListDirectories.map((directory) => (
                <button
                  key={directory.path}
                  type='button'
                  className='flex w-full items-center gap-2 rounded-lg border px-3 py-2 text-left transition-colors hover:bg-accent'
                  onClick={() => void loadOpenListDirectories(directory.path)}
                >
                  <FolderOpen className='size-4 shrink-0 text-primary' />
                  <strong className='shrink-0 text-sm'>{directory.name}</strong>
                  <code className='min-w-0 truncate text-xs text-muted-foreground'>
                    {directory.path}
                  </code>
                </button>
              ))
            )}
          </div>

          <DialogFooter>
            <Button variant='outline' onClick={closeOpenListDirectoryDialog}>
              取消
            </Button>
            <Button disabled={openListDirectoryLoading} onClick={selectOpenListCurrentDirectory}>
              选择当前目录
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </Main>
  )
}
