import { FormControl, InputLabel, MenuItem, Select } from '@mui/material'
import { useEffect, useState } from 'react'
import { getApiErrorMessage } from '../api/client'
import { getUsers } from '../api/waiCoachApi'
import { getCurrentUserId, setCurrentUserId } from '../currentUser'
import type { CurrentUser } from '../types'

export default function UserSwitcher() {
  const [users, setUsers] = useState<CurrentUser[]>([])
  const [value, setValue] = useState(getCurrentUserId())

  useEffect(() => {
    void getUsers()
      .then(setUsers)
      .catch((err) => {
        console.warn(getApiErrorMessage(err, 'Unable to load users.'))
      })

    const sync = () => setValue(getCurrentUserId())
    window.addEventListener('waicoach-user-changed', sync)
    return () => window.removeEventListener('waicoach-user-changed', sync)
  }, [])

  return (
    <FormControl size="small" sx={{ minWidth: 220, ml: 'auto' }}>
      <InputLabel id="current-user-label" sx={{ color: 'inherit' }}>
        Test as
      </InputLabel>
      <Select
        labelId="current-user-label"
        label="Test as"
        value={users.some((u) => u.id === value) ? value : ''}
        onChange={(e) => {
          const next = String(e.target.value)
          setValue(next)
          setCurrentUserId(next)
          window.location.reload()
        }}
        sx={{
          color: 'inherit',
          '.MuiOutlinedInput-notchedOutline': { borderColor: 'rgba(255,255,255,0.4)' },
          '.MuiSvgIcon-root': { color: 'inherit' },
        }}
      >
        {users.map((user) => (
          <MenuItem key={user.id} value={user.id}>
            {user.name}
          </MenuItem>
        ))}
      </Select>
    </FormControl>
  )
}
