import * as React from 'react'
import { cva, type VariantProps } from 'class-variance-authority'
import { cn } from '@/lib/utils'

const alertVariants = cva(
  'relative w-full rounded-lg border bg-card px-3.5 py-2.5 text-sm grid has-[>svg]:grid-cols-[calc(var(--spacing)*4)_1fr] grid-cols-[0_1fr] has-[>svg]:gap-x-2.5 gap-y-0.5 items-start [&>svg]:size-4 [&>svg]:translate-y-0.5',
  {
    variants: {
      variant: {
        default: 'text-card-foreground [&>svg]:text-muted-foreground',
        destructive:
          'border-l-[3px] border-l-destructive text-foreground [&>svg]:text-destructive *:data-[slot=alert-title]:text-destructive',
        warning:
          'border-l-[3px] border-l-amber-500 text-foreground [&>svg]:text-amber-600 dark:[&>svg]:text-amber-400',
        success:
          'border-l-[3px] border-l-emerald-500 text-foreground [&>svg]:text-emerald-600 dark:[&>svg]:text-emerald-400',
        info:
          'border-l-[3px] border-l-sky-500 text-foreground [&>svg]:text-sky-600 dark:[&>svg]:text-sky-400',
      },
    },
    defaultVariants: {
      variant: 'default',
    },
  }
)

function Alert({
  className,
  variant,
  ...props
}: React.ComponentProps<'div'> & VariantProps<typeof alertVariants>) {
  return (
    <div
      data-slot='alert'
      role='alert'
      className={cn(alertVariants({ variant }), className)}
      {...props}
    />
  )
}

function AlertTitle({ className, ...props }: React.ComponentProps<'div'>) {
  return (
    <div
      data-slot='alert-title'
      className={cn(
        'col-start-2 min-h-4 text-sm font-medium leading-snug tracking-tight break-words',
        className
      )}
      {...props}
    />
  )
}

function AlertDescription({
  className,
  ...props
}: React.ComponentProps<'div'>) {
  return (
    <div
      data-slot='alert-description'
      className={cn(
        'col-start-2 grid justify-items-start gap-1 text-xs leading-relaxed text-muted-foreground [&_p]:leading-relaxed',
        className
      )}
      {...props}
    />
  )
}

export { Alert, AlertTitle, AlertDescription }
