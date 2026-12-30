import { useCallback, useEffect, useMemo, useState } from 'react'
import { toast } from 'sonner'
import {
  AlertTriangle,
  Bot,
  Check,
  ChevronDown,
  Copy,
  ExternalLink,
  Key,
  Loader2,
  Plus,
  RefreshCw,
  Trash2
} from 'lucide-react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import type {
  ApiKeyItem,
  ApiKeyScope,
  CreateApiKeyRequest,
  CreateApiKeyResponse
} from '@/types'
import { apiKeyScopeLabelMap } from '@/types'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { EmptyState } from '@/components/empty-state'
import { LoadErrorAlert } from '@/components/page-error-alert'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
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
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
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
import { formatDate } from '@/lib/format'

const EXPIRY_OPTIONS = [
  { value: '30', label: '30 天' },
  { value: '90', label: '90 天（推荐）' },
  { value: '365', label: '365 天' },
  { value: 'never', label: '永不过期' }
] as const

const SCOPE_OPTIONS: { value: ApiKeyScope; label: string; summary: string }[] = [
  { value: 1, label: '只读（Read）', summary: '仅允许查询接口，适合只读监控与状态播报' },
  { value: 2, label: '操作（Operate）', summary: '允许管理直播间、录制、转码、上传与恢复，禁止修改系统设置与高危批量删除' },
  { value: 3, label: '管理员（Admin）', summary: '允许全部业务与系统设置接口（仍永久禁止修改密码、SSO 与 API 密钥）' }
]

function scopeBadgeClass(scope: ApiKeyScope) {
  if (scope === 1) {
    return 'border-sky-500/30 bg-sky-500/10 text-sky-700 dark:text-sky-300'
  }
  if (scope === 2) {
    return 'border-emerald-500/30 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300'
  }
  return 'border-amber-500/30 bg-amber-500/10 text-amber-700 dark:text-amber-300'
}

function isKeyExpired(key: ApiKeyItem) {
  if (!key.expiresAt) return false
  return new Date(key.expiresAt).getTime() <= Date.now()
}

export function ApiKeysSection({ active }: { active: boolean }) {
  const [keys, setKeys] = useState<ApiKeyItem[]>([])
  const [loading, setLoading] = useState(false)
  const [loadedOnce, setLoadedOnce] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [togglingIds, setTogglingIds] = useState<Set<string>>(() => new Set())
  const [deleteTarget, setDeleteTarget] = useState<ApiKeyItem | null>(null)
  const [deleting, setDeleting] = useState(false)

  const [createOpen, setCreateOpen] = useState(false)
  const [creating, setCreating] = useState(false)
  const [name, setName] = useState('')
  const [scope, setScope] = useState<ApiKeyScope>(2)
  const [expiry, setExpiry] = useState<string>('90')

  const [createdKey, setCreatedKey] = useState<CreateApiKeyResponse | null>(null)
  const [copiedPlaintext, setCopiedPlaintext] = useState(false)
  const [copiedSchema, setCopiedSchema] = useState(false)
  const [exampleOpen, setExampleOpen] = useState(false)
  const [mobileGuideOpen, setMobileGuideOpen] = useState(false)

  const origin = useMemo(
    () => (typeof window !== 'undefined' ? window.location.origin : ''),
    []
  )
  const aiOpenApiUrl = `${origin}/api/openapi/ai.json`
  const swaggerUrl = `${origin}/swagger`

  const curlExample = useMemo(
    () =>
      `# 查询全部直播间\ncurl -H "X-API-Key: lr_live_your_key_here" "${origin}/api/live-rooms"\n\n# 快速添加直播间\ncurl -X POST "${origin}/api/live-rooms" \\\n  -H "X-API-Key: lr_live_your_key_here" \\\n  -H "Content-Type: application/json" \\\n  -d '{"url":"https://live.bilibili.com/21452505"}'`,
    [origin]
  )

  const loadKeys = useCallback(async () => {
    setLoading(true)
    setLoadError('')
    try {
      const { data } = await apiClient.get<ApiKeyItem[]>('/auth/api-keys')
      setKeys(Array.isArray(data) ? data : [])
      setLoadedOnce(true)
    } catch (error) {
      setLoadError(getApiErrorMessage(error, '加载 API 密钥列表失败，请稍后重试'))
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    if (active && !loadedOnce && !loading) {
      void loadKeys()
    }
  }, [active, loadedOnce, loading, loadKeys])

  const copyText = async (text: string, onDone?: () => void) => {
    try {
      await navigator.clipboard.writeText(text)
      onDone?.()
      toast.success('已复制到剪贴板')
    } catch {
      toast.error('复制失败，请手动选中复制')
    }
  }

  const handleCreate = async (event: React.FormEvent) => {
    event.preventDefault()
    const trimmed = name.trim()
    if (!trimmed) {
      toast.warning('请输入密钥名称')
      return
    }

    setCreating(true)
    try {
      const payload: CreateApiKeyRequest = {
        name: trimmed,
        scope,
        expiresInDays: expiry === 'never' ? null : Number(expiry)
      }
      const { data } = await apiClient.post<CreateApiKeyResponse>('/auth/api-keys', payload)
      setKeys((prev) => [data.apiKey, ...prev])
      setCreateOpen(false)
      setName('')
      setScope(2)
      setExpiry('90')
      setCopiedPlaintext(false)
      setCreatedKey(data)
      toast.success('API 密钥已创建')
    } catch (error) {
      toast.error(getApiErrorMessage(error, '创建 API 密钥失败'))
    } finally {
      setCreating(false)
    }
  }

  const toggleEnabled = async (item: ApiKeyItem, nextEnabled: boolean) => {
    if (togglingIds.has(item.id)) return
    const previousEnabled = item.isEnabled

    setTogglingIds((prev) => {
      const next = new Set(prev)
      next.add(item.id)
      return next
    })
    setKeys((prev) =>
      prev.map((row) => (row.id === item.id ? { ...row, isEnabled: nextEnabled } : row))
    )

    try {
      const { data } = await apiClient.patch<ApiKeyItem>(`/auth/api-keys/${item.id}`, {
        isEnabled: nextEnabled
      })
      setKeys((prev) => prev.map((row) => (row.id === data.id ? data : row)))
      toast.success(nextEnabled ? '密钥已启用' : '密钥已停用')
    } catch (error) {
      setKeys((prev) =>
        prev.map((row) => (row.id === item.id ? { ...row, isEnabled: previousEnabled } : row))
      )
      toast.error(getApiErrorMessage(error, '更新密钥状态失败'))
    } finally {
      setTogglingIds((prev) => {
        const next = new Set(prev)
        next.delete(item.id)
        return next
      })
    }
  }

  const confirmDelete = async () => {
    if (!deleteTarget) return
    setDeleting(true)
    try {
      await apiClient.delete(`/auth/api-keys/${deleteTarget.id}`)
      setKeys((prev) => prev.filter((row) => row.id !== deleteTarget.id))
      toast.success(`已吊销密钥「${deleteTarget.name}」`)
      setDeleteTarget(null)
    } catch (error) {
      toast.error(getApiErrorMessage(error, '吊销密钥失败'))
    } finally {
      setDeleting(false)
    }
  }

  return (
    <div className='grid gap-4'>
      <Card className='gap-0 overflow-hidden py-0'>
        <button
          type='button'
          className={`flex w-full items-center justify-between gap-3 bg-muted/30 px-4 py-3 text-left sm:hidden ${mobileGuideOpen ? 'border-b' : ''}`}
          aria-expanded={mobileGuideOpen}
          onClick={() => setMobileGuideOpen((open) => !open)}
        >
          <span className='flex min-w-0 items-center gap-2.5'>
            <span className='flex size-7 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
              <Bot className='size-3.5' />
            </span>
            <span className='truncate text-sm font-semibold'>第三方 AI 与 OpenAPI 接入</span>
          </span>
          <ChevronDown
            className={`size-4 shrink-0 text-muted-foreground transition-transform ${mobileGuideOpen ? 'rotate-180' : ''}`}
          />
        </button>

        <CardHeader className='hidden grid-cols-[auto_minmax(0,1fr)] items-center gap-3 border-b bg-muted/30 px-5 py-3.5 sm:grid'>
          <span className='flex size-8 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs'>
            <Bot className='size-4' />
          </span>
          <CardTitle className='text-sm font-semibold'>第三方 AI 与 OpenAPI 接入</CardTitle>
        </CardHeader>

        <CardContent
          className={`${mobileGuideOpen ? 'block' : 'hidden'} space-y-3.5 p-4 sm:block sm:p-5`}
        >
          <div className='space-y-2'>
            <Label className='text-xs text-muted-foreground'>AI 专用 OpenAPI Schema 地址（匿名只读）</Label>
            <div className='flex flex-col gap-2 sm:flex-row sm:items-center'>
              <code className='min-w-0 flex-1 truncate rounded-lg border bg-muted/50 px-3 py-2 font-mono text-xs'>
                {aiOpenApiUrl}
              </code>
              <div className='flex shrink-0 items-center gap-2'>
                <Button
                  type='button'
                  size='sm'
                  variant='outline'
                  onClick={() =>
                    void copyText(aiOpenApiUrl, () => {
                      setCopiedSchema(true)
                      window.setTimeout(() => setCopiedSchema(false), 1800)
                    })
                  }
                >
                  {copiedSchema ? <Check className='size-3.5 text-emerald-600' /> : <Copy className='size-3.5' />}
                  复制链接
                </Button>
                <Button type='button' size='sm' variant='outline' asChild>
                  <a href={swaggerUrl} target='_blank' rel='noreferrer'>
                    <ExternalLink className='size-3.5' />
                    Swagger
                  </a>
                </Button>
              </div>
            </div>
          </div>

          <Collapsible open={exampleOpen} onOpenChange={setExampleOpen}>
            <CollapsibleTrigger asChild>
              <Button
                type='button'
                variant='ghost'
                size='sm'
                className='-ms-2 h-8 px-2 text-xs text-muted-foreground hover:text-foreground'
              >
                <ChevronDown
                  className={`size-3.5 transition-transform ${exampleOpen ? 'rotate-180' : ''}`}
                />
                查看调用与 AI 工具导入示例
              </Button>
            </CollapsibleTrigger>
            <CollapsibleContent className='mt-2 space-y-2.5'>
              <div className='rounded-lg border bg-muted/40 p-3 text-xs leading-relaxed text-muted-foreground'>
                <div>1. 在 Custom GPT Actions / Dify / Coze 中导入上方 OpenAPI URL。</div>
                <div>2. 认证方式选择 API Key（Header），Header 名称填写 <code>X-API-Key</code>，填入下方创建的密钥即可。</div>
                <div>3. 安全约束：任何权限的 API 密钥均禁止修改账号密码、单点登录配置或管理 API 密钥。</div>
              </div>
              <div className='relative'>
                <pre className='overflow-x-auto rounded-lg border bg-zinc-950 p-3 font-mono text-[11px] leading-relaxed text-zinc-100'>
                  {curlExample}
                </pre>
                <Button
                  type='button'
                  size='sm'
                  variant='secondary'
                  className='absolute top-2 right-2 h-7 px-2 text-[11px]'
                  onClick={() => void copyText(curlExample)}
                >
                  <Copy className='size-3' />
                  复制
                </Button>
              </div>
            </CollapsibleContent>
          </Collapsible>
        </CardContent>
      </Card>

      <Card className='gap-0 overflow-hidden py-0'>
        <CardHeader className='flex flex-row items-center justify-between gap-3 border-b bg-muted/30 px-4 py-3 sm:px-5 sm:py-3.5'>
          <div className='flex min-w-0 items-center gap-2.5 sm:gap-3'>
            <span className='flex size-7 shrink-0 items-center justify-center rounded-lg border bg-background text-muted-foreground shadow-xs sm:size-8'>
              <Key className='size-3.5 sm:size-4' />
            </span>
            <CardTitle className='truncate text-sm font-semibold'>API 密钥</CardTitle>
          </div>
          <div className='flex shrink-0 items-center gap-2'>
            <Tooltip>
              <TooltipTrigger asChild>
                <Button
                  type='button'
                  size='icon'
                  variant='outline'
                  className='size-8'
                  aria-label='刷新密钥列表'
                  disabled={loading}
                  onClick={() => void loadKeys()}
                >
                  <RefreshCw className={`size-3.5 ${loading ? 'animate-spin' : ''}`} />
                </Button>
              </TooltipTrigger>
              <TooltipContent>刷新</TooltipContent>
            </Tooltip>
            <Button type='button' size='sm' onClick={() => setCreateOpen(true)}>
              <Plus className='size-4' />
              创建密钥
            </Button>
          </div>
        </CardHeader>

        <CardContent className='p-4 sm:p-6'>
          {loadError ? (
            <LoadErrorAlert message={loadError} onRetry={() => void loadKeys()} />
          ) : loading && !loadedOnce ? (
            <div className='space-y-2.5'>
              {Array.from({ length: 3 }).map((_, idx) => (
                <Skeleton key={idx} className='h-12 w-full rounded-lg' />
              ))}
            </div>
          ) : keys.length === 0 ? (
            <EmptyState
              icon={<Key className='size-5' />}
              title='暂无 API 密钥'
              description='创建后可提供给 ChatGPT、Dify、Coze 或自动化脚本安全访问本系统。'
              actionText='创建首个密钥'
              onAction={() => setCreateOpen(true)}
            />
          ) : (
            <>
              <div className='hidden overflow-x-auto rounded-lg border md:block'>
                <Table>
                  <TableHeader>
                    <TableRow>
                      <TableHead>名称</TableHead>
                      <TableHead>密钥前缀</TableHead>
                      <TableHead>权限</TableHead>
                      <TableHead>状态 / 过期时间</TableHead>
                      <TableHead>最近使用</TableHead>
                      <TableHead className='text-right'>操作</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {keys.map((item) => {
                      const expired = isKeyExpired(item)
                      return (
                        <TableRow key={item.id}>
                          <TableCell className='font-medium'>{item.name}</TableCell>
                          <TableCell>
                            <code className='rounded bg-muted px-1.5 py-0.5 font-mono text-xs'>
                              {item.keyPrefix}
                            </code>
                          </TableCell>
                          <TableCell>
                            <Badge variant='outline' className={scopeBadgeClass(item.scope)}>
                              {apiKeyScopeLabelMap[item.scope] ?? item.scope}
                            </Badge>
                          </TableCell>
                          <TableCell className='text-xs text-muted-foreground'>
                            {expired ? (
                              <Badge variant='destructive' className='h-5 px-1.5 text-[11px]'>
                                已过期
                              </Badge>
                            ) : item.expiresAt ? (
                              <span>至 {formatDate(item.expiresAt)}</span>
                            ) : (
                              <span>永不过期</span>
                            )}
                          </TableCell>
                          <TableCell className='text-xs text-muted-foreground'>
                            {item.lastUsedAt ? (
                              <div>
                                <div>{formatDate(item.lastUsedAt)}</div>
                                {item.lastUsedIp && (
                                  <div className='font-mono text-[11px] opacity-80'>{item.lastUsedIp}</div>
                                )}
                              </div>
                            ) : (
                              <span>尚未使用</span>
                            )}
                          </TableCell>
                          <TableCell className='text-right'>
                            <div className='inline-flex items-center justify-end gap-2'>
                              <Tooltip>
                                <TooltipTrigger asChild>
                                  <span className='inline-flex items-center'>
                                    <Switch
                                      aria-label={`启用或停用密钥 ${item.name}`}
                                      checked={item.isEnabled}
                                      disabled={expired || togglingIds.has(item.id)}
                                      onCheckedChange={(checked) => void toggleEnabled(item, checked)}
                                    />
                                  </span>
                                </TooltipTrigger>
                                <TooltipContent>{item.isEnabled ? '已启用' : '已停用'}</TooltipContent>
                              </Tooltip>
                              <Tooltip>
                                <TooltipTrigger asChild>
                                  <Button
                                    type='button'
                                    size='icon'
                                    variant='ghost'
                                    className='size-8 text-muted-foreground hover:text-destructive'
                                    aria-label={`吊销密钥 ${item.name}`}
                                    onClick={() => setDeleteTarget(item)}
                                  >
                                    <Trash2 className='size-4' />
                                  </Button>
                                </TooltipTrigger>
                                <TooltipContent>吊销并删除</TooltipContent>
                              </Tooltip>
                            </div>
                          </TableCell>
                        </TableRow>
                      )
                    })}
                  </TableBody>
                </Table>
              </div>

              <div className='grid min-w-0 gap-2.5 md:hidden'>
                {keys.map((item) => {
                  const expired = isKeyExpired(item)
                  return (
                    <div
                      key={item.id}
                      className='min-w-0 overflow-hidden rounded-xl border bg-card p-3.5'
                    >
                      <div className='flex min-w-0 items-start justify-between gap-2'>
                        <div className='min-w-0 flex-1'>
                          <div className='truncate text-sm font-medium'>{item.name}</div>
                          <code className='mt-1 inline-block max-w-full truncate rounded bg-muted px-1.5 py-0.5 font-mono text-[11px]'>
                            {item.keyPrefix}
                          </code>
                        </div>
                        <Badge variant='outline' className={scopeBadgeClass(item.scope)}>
                          {apiKeyScopeLabelMap[item.scope] ?? item.scope}
                        </Badge>
                      </div>
                      <div className='mt-2.5 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-muted-foreground'>
                        <span>
                          {expired
                            ? '已过期'
                            : item.expiresAt
                              ? `有效期至 ${formatDate(item.expiresAt)}`
                              : '永不过期'}
                        </span>
                        <span>
                          最近使用：{item.lastUsedAt ? formatDate(item.lastUsedAt) : '尚未使用'}
                        </span>
                      </div>
                      <div className='mt-3 flex items-center justify-between border-t pt-2.5'>
                        <div className='flex items-center gap-2 text-xs text-muted-foreground'>
                          <Switch
                            aria-label={`启用或停用密钥 ${item.name}`}
                            checked={item.isEnabled}
                            disabled={expired || togglingIds.has(item.id)}
                            onCheckedChange={(checked) => void toggleEnabled(item, checked)}
                          />
                          <span>{item.isEnabled ? '已启用' : '已停用'}</span>
                        </div>
                        <Button
                          type='button'
                          size='sm'
                          variant='ghost'
                          className='h-7 px-2 text-xs text-destructive hover:text-destructive'
                          onClick={() => setDeleteTarget(item)}
                        >
                          <Trash2 className='size-3.5' />
                          吊销
                        </Button>
                      </div>
                    </div>
                  )
                })}
              </div>
            </>
          )}
        </CardContent>
      </Card>

      <Dialog
        open={createOpen}
        onOpenChange={(next) => {
          if (!next && creating) return
          setCreateOpen(next)
        }}
      >
        <DialogContent className='sm:max-w-[480px]'>
          <DialogHeader>
            <DialogTitle>创建 API 密钥</DialogTitle>
            <DialogDescription>
              为第三方 AI 或自动化工具创建独立密钥，按最小权限原则选择范围。
            </DialogDescription>
          </DialogHeader>
          <form onSubmit={(event) => void handleCreate(event)} className='space-y-4'>
            <div className='space-y-2'>
              <Label htmlFor='api-key-name'>密钥名称</Label>
              <Input
                id='api-key-name'
                value={name}
                onChange={(event) => setName(event.target.value)}
                placeholder='例如：ChatGPT 录制助手 / Dify 工作流'
                maxLength={128}
                autoFocus
              />
            </div>

            <div className='space-y-2'>
              <Label>权限范围</Label>
              <Select
                value={String(scope)}
                onValueChange={(value) => setScope(Number(value) as ApiKeyScope)}
              >
                <SelectTrigger className='w-full'>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {SCOPE_OPTIONS.map((opt) => (
                    <SelectItem key={opt.value} value={String(opt.value)}>
                      {opt.label}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
              <p className='text-xs text-muted-foreground'>
                {SCOPE_OPTIONS.find((opt) => opt.value === scope)?.summary}
              </p>
            </div>

            <div className='space-y-2'>
              <Label>有效期</Label>
              <Select value={expiry} onValueChange={setExpiry}>
                <SelectTrigger className='w-full'>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {EXPIRY_OPTIONS.map((opt) => (
                    <SelectItem key={opt.value} value={opt.value}>
                      {opt.label}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>

            <DialogFooter>
              <Button
                type='button'
                variant='outline'
                disabled={creating}
                onClick={() => setCreateOpen(false)}
              >
                取消
              </Button>
              <Button type='submit' disabled={creating || !name.trim()}>
                {creating && <Loader2 className='size-4 animate-spin' />}
                生成密钥
              </Button>
            </DialogFooter>
          </form>
        </DialogContent>
      </Dialog>

      <Dialog
        open={Boolean(createdKey)}
        onOpenChange={(next) => {
          if (!next) setCreatedKey(null)
        }}
      >
        <DialogContent className='sm:max-w-[540px]'>
          <DialogHeader>
            <DialogTitle>API 密钥已创建</DialogTitle>
            <DialogDescription>
              请立即复制并妥善保存此密钥。关闭弹窗后系统将无法再次展示完整明文。
            </DialogDescription>
          </DialogHeader>

          {createdKey && (
            <div className='space-y-4'>
              <Alert className='border-amber-500/40 bg-amber-500/10 text-amber-900 dark:text-amber-200'>
                <AlertTriangle className='size-4 text-amber-600 dark:text-amber-400' />
                <AlertTitle>仅展示一次</AlertTitle>
                <AlertDescription>
                  请勿将密钥提交到代码仓库或公开对话。若不慎泄露，请立即在此页面吊销。
                </AlertDescription>
              </Alert>

              <div className='space-y-1.5'>
                <Label className='text-xs text-muted-foreground'>完整 API 密钥（{createdKey.apiKey.name}）</Label>
                <div className='flex items-center gap-2'>
                  <code className='min-w-0 flex-1 break-all rounded-lg border bg-muted/60 px-3 py-2.5 font-mono text-xs select-all'>
                    {createdKey.plaintextKey}
                  </code>
                  <Button
                    type='button'
                    size='sm'
                    onClick={() =>
                      void copyText(createdKey.plaintextKey, () => setCopiedPlaintext(true))
                    }
                  >
                    {copiedPlaintext ? <Check className='size-4' /> : <Copy className='size-4' />}
                    {copiedPlaintext ? '已复制' : '复制'}
                  </Button>
                </div>
              </div>
            </div>
          )}

          <DialogFooter>
            <Button onClick={() => setCreatedKey(null)}>我已妥善保存</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      <ConfirmDialog
        open={Boolean(deleteTarget)}
        onOpenChange={(open) => !open && !deleting && setDeleteTarget(null)}
        title='吊销 API 密钥'
        desc={
          deleteTarget
            ? `确认吊销密钥「${deleteTarget.name}」（${deleteTarget.keyPrefix}）吗？吊销后使用该密钥的第三方 AI 与脚本将立即失去访问权限。`
            : ''
        }
        confirmText='确认吊销'
        cancelBtnText='取消'
        destructive
        isLoading={deleting}
        handleConfirm={() => void confirmDelete()}
        className='sm:max-w-md'
      />
    </div>
  )
}
