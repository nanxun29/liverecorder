import { ChevronLeft, ChevronRight } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'

export function PaginationBar({
  page,
  totalPages,
  onPageChange,
  className
}: {
  page: number
  totalPages: number
  onPageChange: (page: number) => void
  className?: string
}) {
  if (totalPages <= 1) {
    return null
  }

  const pages: (number | 'ellipsis')[] = []
  for (let index = 1; index <= totalPages; index += 1) {
    if (
      index === 1 ||
      index === totalPages ||
      Math.abs(index - page) <= 1
    ) {
      pages.push(index)
    } else if (pages[pages.length - 1] !== 'ellipsis') {
      pages.push('ellipsis')
    }
  }

  return (
    <nav
      className={cn('flex flex-wrap items-center justify-center gap-1.5', className)}
      aria-label='分页'
    >
      <Button
        variant='outline'
        size='sm'
        disabled={page <= 1}
        onClick={() => onPageChange(page - 1)}
        aria-label='上一页'
      >
        <ChevronLeft className='size-4' />
        上一页
      </Button>
      <div className='hidden items-center gap-1 sm:flex'>
        {pages.map((item, index) =>
          item === 'ellipsis' ? (
            <span key={`ellipsis-${index}`} className='px-1 text-xs text-muted-foreground'>
              …
            </span>
          ) : (
            <Button
              key={item}
              size='sm'
              variant={item === page ? 'default' : 'outline'}
              className='min-w-8 px-2'
              onClick={() => onPageChange(item)}
            >
              {item}
            </Button>
          )
        )}
      </div>
      <span className='px-2 text-xs text-muted-foreground sm:hidden'>
        {page} / {totalPages}
      </span>
      <Button
        variant='outline'
        size='sm'
        disabled={page >= totalPages}
        onClick={() => onPageChange(page + 1)}
        aria-label='下一页'
      >
        下一页
        <ChevronRight className='size-4' />
      </Button>
    </nav>
  )
}
