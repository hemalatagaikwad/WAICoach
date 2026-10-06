export const CUSTOMER_GENDERS = [
  { code: 'Male', label: 'Male', defaultVoiceName: 'en-US-GuyNeural' },
  { code: 'Female', label: 'Female', defaultVoiceName: 'en-US-JennyNeural' },
  { code: 'Neutral', label: 'Neutral', defaultVoiceName: 'en-US-AriaNeural' },
] as const

export const CUSTOMER_VOICES = [
  { voiceName: 'en-US-JennyNeural', label: 'Jenny (US, female)', gender: 'Female' },
  { voiceName: 'en-US-AriaNeural', label: 'Aria (US, female)', gender: 'Female' },
  { voiceName: 'en-US-GuyNeural', label: 'Guy (US, male)', gender: 'Male' },
  { voiceName: 'en-US-DavisNeural', label: 'Davis (US, male)', gender: 'Male' },
  { voiceName: 'en-US-JasonNeural', label: 'Jason (US, male)', gender: 'Male' },
  { voiceName: 'en-US-TonyNeural', label: 'Tony (US, male)', gender: 'Male' },
  { voiceName: 'en-US-SaraNeural', label: 'Sara (US, female)', gender: 'Female' },
  { voiceName: 'en-GB-SoniaNeural', label: 'Sonia (UK, female)', gender: 'Female' },
  { voiceName: 'en-GB-RyanNeural', label: 'Ryan (UK, male)', gender: 'Male' },
] as const

export function defaultVoiceForGender(gender: string): string {
  return CUSTOMER_GENDERS.find((g) => g.code === gender)?.defaultVoiceName ?? 'en-US-JennyNeural'
}

export function voiceLabel(voiceName: string | null | undefined): string {
  if (!voiceName) return '—'
  return CUSTOMER_VOICES.find((v) => v.voiceName === voiceName)?.label ?? voiceName
}
