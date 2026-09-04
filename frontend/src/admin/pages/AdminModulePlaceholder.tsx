import { Box } from '@mui/material'
import { AdminPageHeader, UnavailableState } from '../components/AdminPrimitives'

export default function AdminModulePlaceholder({
  title,
  endpointHint,
}: {
  title: string
  endpointHint: string
}) {
  return (
    <Box>
      <AdminPageHeader
        title={title}
        subtitle="This module is stubbed in navigation only. Full UI ships after Dashboard and Participants."
      />
      <UnavailableState title={`${title} module`} endpointHint={endpointHint} />
    </Box>
  )
}
