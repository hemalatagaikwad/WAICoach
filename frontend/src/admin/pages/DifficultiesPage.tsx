import { useEffect, useState } from 'react'
import {
  Alert,
  Box,
  Paper,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
} from '@mui/material'
import { getApiErrorMessage } from '../../api/client'
import { getAdminDifficulties } from '../api/adminApi'
import { AdminPageHeader, EmptyState, LoadingBlock } from '../components/AdminPrimitives'
import type { DifficultyMaster } from '../types'

/** Fixed master — Read only (Green / Yellow / Red). */
export default function DifficultiesPage() {
  const [items, setItems] = useState<DifficultyMaster[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true
    void getAdminDifficulties()
      .then((data) => {
        if (active) setItems(data)
      })
      .catch((err) => {
        if (active) setError(getApiErrorMessage(err, 'Unable to load difficulties.'))
      })
      .finally(() => {
        if (active) setLoading(false)
      })
    return () => {
      active = false
    }
  }, [])

  return (
    <Box>
      <AdminPageHeader
        title="Difficulty"
        subtitle="Fixed master values. Create / Update / Delete are intentionally not available."
      />
      <Alert severity="info" sx={{ mb: 2 }}>
        Difficulty is a fixed list (Green, Yellow, Red). Only Read is supported.
      </Alert>

      {loading ? (
        <LoadingBlock />
      ) : error ? (
        <EmptyState title="Unable to load difficulties" description={error} />
      ) : (
        <TableContainer component={Paper} elevation={0} sx={{ border: '1px solid', borderColor: 'divider' }}>
          <Table size="small">
            <TableHead>
              <TableRow>
                <TableCell>Code</TableCell>
                <TableCell>Name</TableCell>
                <TableCell>Description</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {items.map((row) => (
                <TableRow key={row.code}>
                  <TableCell>{row.code}</TableCell>
                  <TableCell>{row.name}</TableCell>
                  <TableCell>{row.description}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}
    </Box>
  )
}
