import { Search, X } from 'lucide-react'
import { Input } from '@/components/ui/input'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { cn } from '@/lib/utils'

export function SearchInput({
  value,
  onChange,
  onClear,
  placeholder,
  id,
  className,
  inputClassName,
  'aria-label': ariaLabel,
}: {
  value: string
  onChange: (value: string) => void
  onClear?: () => void
  placeholder?: string
  id?: string
  className?: string
  inputClassName?: string
  'aria-label'?: string
}) {
  const handleClear = () => {
    if (onClear) {
      onClear()
    } else {
      onChange('')
    }
  }

  return (
    <div className={cn('relative w-full', className)}>
      <Search className='pointer-events-none absolute top-1/2 inset-s-2.5 size-4 -translate-y-1/2 text-muted-foreground' />
      <Input
        id={id}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        placeholder={placeholder}
        aria-label={ariaLabel ?? placeholder}
        className={cn('ps-8', value && 'pe-8', inputClassName)}
      />
      {value && (
        <Tooltip>
          <TooltipTrigger asChild>
            <button
              type='button'
              onClick={handleClear}
              aria-label='清除搜索'
              className='absolute top-1/2 inset-e-1.5 inline-flex size-6 -translate-y-1/2 items-center justify-center rounded-sm text-muted-foreground transition-colors hover:bg-accent hover:text-foreground'
            >
              <X className='size-3.5' />
            </button>
          </TooltipTrigger>
          <TooltipContent>清除搜索</TooltipContent>
        </Tooltip>
      )}
    </div>
  )
}
