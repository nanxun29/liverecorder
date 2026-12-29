import { useState, type ReactNode } from 'react'
import { AlertTriangle, Check, CheckCircle2, Copy, XCircle } from 'lucide-react'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { cn } from '@/lib/utils'

export function Field({
  label,
  hint,
  htmlFor,
  children,
  className
}: {
  label?: ReactNode
  hint?: ReactNode
  htmlFor?: string
  children: ReactNode
  className?: string
}) {
  return (
    <div className={cn('grid min-w-0 gap-2', className)}>
      {label && (
        <Label htmlFor={htmlFor} className='text-[13px] font-medium text-foreground'>
          {label}
        </Label>
      )}
      {children}
      {hint && <p className='text-xs leading-relaxed text-muted-foreground'>{hint}</p>}
    </div>
  )
}

export function SwitchField({
  label,
  checked,
  onCheckedChange,
  disabled,
  className
}: {
  label: ReactNode
  checked: boolean
  onCheckedChange: (checked: boolean) => void
  disabled?: boolean
  className?: string
}) {
  return (
    <Label
      className={cn(
        'flex min-h-9 cursor-pointer items-center justify-between gap-3 rounded-lg border bg-card px-3 py-2 font-normal transition-colors',
        disabled ? 'cursor-not-allowed opacity-60' : 'hover:bg-muted/40',
        className
      )}
    >
      <span className='text-[13px] font-medium text-foreground'>{label}</span>
      <Switch checked={checked} onCheckedChange={onCheckedChange} disabled={disabled} />
    </Label>
  )
}

export function TokenChips({ tokens }: { tokens: string[] }) {
  const [copiedToken, setCopiedToken] = useState<string | null>(null)

  const handleCopy = async (token: string) => {
    try {
      await navigator.clipboard.writeText(token)
      setCopiedToken(token)
      window.setTimeout(() => {
        setCopiedToken((prev) => (prev === token ? null : prev))
      }, 1500)
    } catch {
      // Clipboard may be unavailable in insecure contexts.
    }
  }

  return (
    <div className='flex flex-wrap gap-1.5'>
      {tokens.map((token) => {
        const isCopied = copiedToken === token
        return (
          <Tooltip key={token}>
            <TooltipTrigger asChild>
              <button
                type='button'
                onClick={() => void handleCopy(token)}
                className={cn(
                  'inline-flex items-center gap-1 rounded-md border bg-muted/60 px-2 py-0.5 font-mono text-xs transition-colors',
                  isCopied
                    ? 'border-emerald-500/40 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300'
                    : 'text-muted-foreground hover:border-foreground/30 hover:bg-accent hover:text-foreground'
                )}
              >
                <span>{token}</span>
                {isCopied ? (
                  <Check className='size-3 shrink-0' />
                ) : (
                  <Copy className='size-3 shrink-0 opacity-60' />
                )}
              </button>
            </TooltipTrigger>
            <TooltipContent>{isCopied ? '已复制' : '点击复制变量'}</TooltipContent>
          </Tooltip>
        )
      })}
    </div>
  )
}

export function TokenChipGroups({
  groups
}: {
  groups: Array<{ label: string; tokens: string[] }>
}) {
  return (
    <div className='grid min-w-0 gap-2.5'>
      {groups.map((group) => (
        <div key={group.label} className='grid min-w-0 gap-1.5'>
          <div className='text-[11px] font-medium text-muted-foreground/80'>{group.label}</div>
          <TokenChips tokens={group.tokens} />
        </div>
      ))}
    </div>
  )
}

export function TestResultBox({
  tone,
  title,
  children
}: {
  tone: 'success' | 'warning' | 'error'
  title: ReactNode
  children?: ReactNode
}) {
  const Icon =
    tone === 'success' ? CheckCircle2 : tone === 'error' ? XCircle : AlertTriangle
  const toneClass =
    tone === 'success'
      ? 'border-l-emerald-500 [&_.result-icon]:text-emerald-600 dark:[&_.result-icon]:text-emerald-400'
      : tone === 'error'
        ? 'border-l-destructive [&_.result-icon]:text-destructive'
        : 'border-l-amber-500 [&_.result-icon]:text-amber-600 dark:[&_.result-icon]:text-amber-400'

  return (
    <div
      className={cn(
        'grid gap-1.5 rounded-lg border border-l-[3px] bg-card px-3.5 py-3 text-[13px] text-foreground',
        toneClass
      )}
    >
      <div className='flex items-start gap-2 font-semibold'>
        <Icon className='result-icon mt-0.5 size-4 shrink-0' />
        <span className='min-w-0 break-words'>{title}</span>
      </div>
      {children && <div className='grid gap-1.5 ps-6 text-muted-foreground'>{children}</div>}
    </div>
  )
}
