import { useNavigate } from '@tanstack/react-router'
import apiClient from '@/api/client'
import { useAuthStore } from '@/stores/auth-store'
import { ConfirmDialog } from '@/components/confirm-dialog'

interface SignOutDialogProps {
  open: boolean
  onOpenChange: (open: boolean) => void
}

export function SignOutDialog({ open, onOpenChange }: SignOutDialogProps) {
  const navigate = useNavigate()

  const handleSignOut = () => {
    const token = useAuthStore.getState().token
    onOpenChange(false)
    if (token) {
      void apiClient
        .post('/auth/logout', undefined, {
          timeout: 3000,
          headers: { Authorization: `Bearer ${token}` }
        })
        .catch(() => {})
    }
    useAuthStore.getState().clearSession()
    void navigate({ to: '/login', replace: true })
  }

  return (
    <ConfirmDialog
      open={open}
      onOpenChange={onOpenChange}
      title='退出登录'
      desc='确认退出当前账号？'
      confirmText='退出登录'
      destructive
      handleConfirm={handleSignOut}
      className='sm:max-w-sm'
    />
  )
}
