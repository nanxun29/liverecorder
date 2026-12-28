import { type ReactNode } from 'react'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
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
        'flex min-h-9 cursor-pointer items-center justify-between gap-3 rounded-lg border bg-card px-3 py-2 font-normal',
        disabled && 'cursor-not-allowed opacity-60',
        className
      )}
    >
      <span className='text-[13px] font-medium text-foreground'>{label}</span>
      <Switch checked={checked} onCheckedChange={onCheckedChange} disabled={disabled} />
    </Label>
  )
}

export function TokenChips({ tokens }: { tokens: string[] }) {
  return (
    <div className='flex flex-wrap gap-1.5'>
      {tokens.map((token) => (
        <span
          key={token}
          className='rounded-md border bg-muted/60 px-2 py-0.5 font-mono text-xs text-muted-foreground'
        >
          {token}
        </span>
      ))}
    </div>
  )
}

export function TestResultBox({
  tone,
  title,
  children
}: {
  tone: 'success' | 'warning'
  title: ReactNode
  children?: ReactNode
}) {
  return (
    <div
      className={cn(
        'grid gap-1.5 rounded-lg border px-3.5 py-3 text-[13px]',
        tone === 'success'
          ? 'border-emerald-500/30 bg-emerald-500/10 text-emerald-800 dark:text-emerald-200'
          : 'border-amber-500/30 bg-amber-500/10 text-amber-800 dark:text-amber-200'
      )}
    >
      <div className='font-semibold'>{title}</div>
      {children}
    </div>
  )
}
