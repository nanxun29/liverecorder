import { useEffect, useState } from 'react'
import { cn } from '@/lib/utils'
import { Separator } from '@/components/ui/separator'
import { SidebarTrigger } from '@/components/ui/sidebar'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'

type HeaderProps = React.HTMLAttributes<HTMLElement> & {
  fixed?: boolean
  ref?: React.Ref<HTMLElement>
}

export function Header({ className, fixed, children, ...props }: HeaderProps) {
  const [offset, setOffset] = useState(0)

  useEffect(() => {
    const onScroll = () => {
      setOffset(document.body.scrollTop || document.documentElement.scrollTop)
    }

    document.addEventListener('scroll', onScroll, { passive: true })
    return () => document.removeEventListener('scroll', onScroll)
  }, [])

  return (
    <header
      className={cn(
        'z-50 h-14',
        fixed && 'header-fixed peer/header sticky top-0 w-[inherit]',
        offset > 10 && fixed ? 'shadow-xs' : 'shadow-none',
        className
      )}
      {...props}
    >
      <div
        className={cn(
          'relative flex h-full items-center gap-2 border-b px-3 sm:gap-3 sm:px-4',
          offset > 10 && fixed
            ? 'border-border/80 after:absolute after:inset-0 after:-z-10 after:bg-background/80 after:backdrop-blur-lg md:in-data-[variant=inset]:after:rounded-t-xl'
            : 'border-border/60 bg-background md:in-data-[variant=inset]:rounded-t-xl'
        )}
      >
        <Tooltip>
          <TooltipTrigger asChild>
            <SidebarTrigger variant='ghost' className='-ms-1 size-8' />
          </TooltipTrigger>
          <TooltipContent side='bottom'>展开 / 收起侧边栏</TooltipContent>
        </Tooltip>
        <Separator orientation='vertical' className='!h-5' />
        {children}
      </div>
    </header>
  )
}
