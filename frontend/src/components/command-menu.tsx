import React from 'react'
import { useNavigate } from '@tanstack/react-router'
import { ArrowRight, Moon, Plus, Radio, Settings, Sun } from 'lucide-react'
import apiClient from '@/api/client'
import type { LiveRoom } from '@/types'
import { useSearch } from '@/context/search-provider'
import { useTheme } from '@/context/theme-provider'
import {
  CommandDialog,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
  CommandSeparator,
} from '@/components/ui/command'
import { sidebarData } from './layout/data/sidebar-data'
import { ScrollArea } from './ui/scroll-area'

const SETTINGS_SECTIONS = [
  { value: 'recording', label: '录制与巡检' },
  { value: 'upload', label: '上传与归档' },
  { value: 'automation', label: '自动化脚本' },
  { value: 'notifications', label: '通知设置' },
  { value: 'platform', label: '平台请求' },
  { value: 'account', label: '账号安全' },
  { value: 'sso', label: '单点登录' },
  { value: 'api-keys', label: 'API 密钥' },
]

export function CommandMenu() {
  const navigate = useNavigate()
  const { open, setOpen } = useSearch()
  const { resolvedTheme, setTheme } = useTheme()
  const [rooms, setRooms] = React.useState<LiveRoom[]>([])

  React.useEffect(() => {
    if (!open) return
    let cancelled = false
    apiClient
      .get<LiveRoom[]>('/live-rooms')
      .then(({ data }) => {
        if (!cancelled) setRooms(Array.isArray(data) ? data : [])
      })
      .catch(() => {
        if (!cancelled) setRooms([])
      })
    return () => {
      cancelled = true
    }
  }, [open])

  const runCommand = React.useCallback(
    (command: () => unknown) => {
      setOpen(false)
      command()
    },
    [setOpen]
  )

  return (
    <CommandDialog modal open={open} onOpenChange={setOpen}>
      <CommandInput placeholder='搜索页面、直播间或操作…' />
      <CommandList>
        <ScrollArea type='hover' className='h-80 pe-1'>
          <CommandEmpty>没有找到匹配结果。</CommandEmpty>
          <CommandGroup heading='快捷操作'>
            <CommandItem
              value='添加直播间 新增'
              onSelect={() =>
                runCommand(() => navigate({ to: '/live-rooms', search: { action: 'create' } }))
              }
            >
              <Plus className='size-4' />
              添加直播间
            </CommandItem>
            <CommandItem
              value='切换主题 深色 浅色'
              onSelect={() =>
                runCommand(() => setTheme(resolvedTheme === 'dark' ? 'light' : 'dark'))
              }
            >
              {resolvedTheme === 'dark' ? <Sun className='size-4' /> : <Moon className='size-4' />}
              切换为{resolvedTheme === 'dark' ? '浅色' : '深色'}主题
            </CommandItem>
          </CommandGroup>
          <CommandSeparator />
          {sidebarData.navGroups.map((group) => (
            <CommandGroup key={group.title} heading={group.title}>
              {group.items.map((navItem, i) =>
                navItem.url ? (
                  <CommandItem
                    key={`${navItem.url}-${i}`}
                    value={navItem.title}
                    onSelect={() => runCommand(() => navigate({ to: navItem.url as string }))}
                  >
                    {navItem.icon ? (
                      <navItem.icon className='size-4' />
                    ) : (
                      <ArrowRight className='size-4' />
                    )}
                    {navItem.title}
                  </CommandItem>
                ) : null
              )}
            </CommandGroup>
          ))}
          <CommandGroup heading='系统设置'>
            {SETTINGS_SECTIONS.map((section) => (
              <CommandItem
                key={section.value}
                value={`设置 ${section.label}`}
                onSelect={() =>
                  runCommand(() =>
                    navigate({ to: '/settings/$section', params: { section: section.value } })
                  )
                }
              >
                <Settings className='size-4' />
                {section.label}
              </CommandItem>
            ))}
          </CommandGroup>
          {rooms.length > 0 && (
            <CommandGroup heading='直播间'>
              {rooms.slice(0, 50).map((room) => {
                const name = room.title || room.anchorName || room.roomId
                return (
                  <CommandItem
                    key={room.id}
                    value={`直播间 ${name} ${room.anchorName ?? ''} ${room.roomId} ${room.platformName}`}
                    onSelect={() =>
                      runCommand(() => navigate({ to: '/live-rooms', search: { q: name } }))
                    }
                  >
                    <Radio className='size-4' />
                    <span className='truncate'>{name}</span>
                    <span className='ms-auto text-xs text-muted-foreground'>
                      {room.platformName}
                    </span>
                  </CommandItem>
                )
              })}
            </CommandGroup>
          )}
        </ScrollArea>
      </CommandList>
    </CommandDialog>
  )
}
