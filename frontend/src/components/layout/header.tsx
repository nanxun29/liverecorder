import { cn } from '@/lib/utils'
import { Separator } from '@/components/ui/separator'
import { SidebarTrigger } from '@/components/ui/sidebar'

type HeaderProps = React.HTMLAttributes<HTMLElement> & {
  fixed?: boolean
  ref?: React.Ref<HTMLElement>
}

export function Header({ className, fixed, children, ...props }: HeaderProps) {
  return (
    <header
      className={cn(
        'z-50 h-14',
        fixed && 'peer/header sticky top-0 w-[inherit]',
        className
      )}
      {...props}
    >
      <div
        className={cn(
          'relative flex h-full items-center gap-2 px-3 sm:gap-3 sm:px-4',
          fixed &&
            'sticky top-0 after:absolute after:inset-0 after:-z-10 after:border-b after:border-border after:bg-background/80 after:backdrop-blur-xl'
        )}
      >
        <SidebarTrigger variant='ghost' className='-ms-1 size-8' />
        <Separator orientation='vertical' className='!h-5' />
        {children}
      </div>
    </header>
  )
}
