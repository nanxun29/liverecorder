import { createFileRoute } from '@tanstack/react-router'
import { DailyReviewsPage } from '@/features/daily-reviews'

export const Route = createFileRoute('/_authenticated/daily-reviews')({
  component: DailyReviewsPage,
})
