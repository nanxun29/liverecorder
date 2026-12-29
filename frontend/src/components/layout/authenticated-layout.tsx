import { useEffect } from 'react'
import { Outlet } from '@tanstack/react-router'
import { getCookie } from '@/lib/cookies'
import { cn } from '@/lib/utils'
import { LayoutProvider } from '@/context/layout-provider'
import { SearchProvider } from '@/context/search-provider'
import { SidebarInset, SidebarProvider } from '@/components/ui/sidebar'
import { AppSidebar } from '@/components/layout/app-sidebar'
import { Header } from '@/components/layout/header'
import { Search } from '@/components/search'
import { ConfigDrawer } from '@/components/config-drawer'
import { ThemeSwitch } from '@/components/theme-switch'
import { ProfileDropdown } from '@/components/profile-dropdown'
import { SkipToMain } from '@/components/skip-to-main'
import { GlobalStatusBanners } from '@/components/global-status-banners'
import { useAuthStore } from '@/stores/auth-store'
import { useOperationsStore } from '@/stores/operations-store'

export function AuthenticatedLayout() {
  const defaultOpen = getCookie('sidebar_state') !== 'false'
  const token = useAuthStore((state) => state.token)

  useEffect(() => {
    const store = useOperationsStore.getState()
    void store.resumeTracked()
    store.connectStream(token)
    return () => {
      useOperationsStore.getState().disconnectStream()
      useOperationsStore.getState().stopFollowing()
    }
  }, [token])

  return (
    <SearchProvider>
      <LayoutProvider>
        <SidebarProvider defaultOpen={defaultOpen}>
          <SkipToMain />
          <AppSidebar />
          <SidebarInset
            className={cn(
              '@container/content',
              'bg-background',
              'md:peer-data-[variant=inset]:border md:peer-data-[variant=inset]:border-border/70',
              'has-data-[layout=fixed]:h-svh',
              'peer-data-[variant=inset]:has-data-[layout=fixed]:h-[calc(100svh-(var(--spacing)*4))]'
            )}
          >
            <Header fixed>
              <Search placeholder='搜索页面或命令…' className='sm:w-64 lg:w-72' />
              <div className='ms-auto flex items-center gap-0.5 sm:gap-1.5'>
                <ThemeSwitch />
                <div className='hidden min-[769px]:block'>
                  <ConfigDrawer />
                </div>
                <div className='min-[769px]:hidden'>
                  <ProfileDropdown />
                </div>
              </div>
            </Header>
            <GlobalStatusBanners />
            <Outlet />
          </SidebarInset>
        </SidebarProvider>
      </LayoutProvider>
    </SearchProvider>
  )
}
