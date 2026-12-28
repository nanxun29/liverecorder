import { createFileRoute } from '@tanstack/react-router'
import { SettingsPage } from '@/features/settings'

export const Route = createFileRoute('/_authenticated/settings/$section')({
  component: function SettingsSectionRoute() {
    const { section } = Route.useParams()
    return <SettingsPage section={section} />
  },
})
