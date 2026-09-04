/** Encode AudioBuffer as 16-bit PCM WAV (mono or stereo preserved; preferred mono 16 kHz for Azure STT). */

export function audioBufferToWav(buffer: AudioBuffer, targetSampleRate = 16000): Blob {
  const channelData = mixToMono(buffer)
  const resampled = resample(channelData, buffer.sampleRate, targetSampleRate)
  const wavBuffer = encodeWav(resampled, targetSampleRate)
  return new Blob([wavBuffer], { type: 'audio/wav' })
}

function createAudioContext(): AudioContext {
  const Ctor =
    window.AudioContext ??
    (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext

  if (!Ctor) {
    throw new Error('Web Audio is not supported in this browser.')
  }

  return new Ctor()
}

export async function blobToWav(blob: Blob, targetSampleRate = 16000): Promise<Blob> {
  const arrayBuffer = await blob.arrayBuffer()
  const audioContext = createAudioContext()
  try {
    const decoded = await audioContext.decodeAudioData(arrayBuffer.slice(0))
    return audioBufferToWav(decoded, targetSampleRate)
  } finally {
    await audioContext.close()
  }
}

function mixToMono(buffer: AudioBuffer): Float32Array {
  if (buffer.numberOfChannels === 1) {
    return buffer.getChannelData(0)
  }

  const length = buffer.length
  const mono = new Float32Array(length)
  for (let channel = 0; channel < buffer.numberOfChannels; channel += 1) {
    const data = buffer.getChannelData(channel)
    for (let i = 0; i < length; i += 1) {
      mono[i] += data[i] / buffer.numberOfChannels
    }
  }
  return mono
}

function resample(input: Float32Array, fromRate: number, toRate: number): Float32Array {
  if (fromRate === toRate) {
    return input
  }

  const ratio = fromRate / toRate
  const newLength = Math.round(input.length / ratio)
  const result = new Float32Array(newLength)

  for (let i = 0; i < newLength; i += 1) {
    const sourceIndex = i * ratio
    const low = Math.floor(sourceIndex)
    const high = Math.min(low + 1, input.length - 1)
    const weight = sourceIndex - low
    result[i] = input[low] * (1 - weight) + input[high] * weight
  }

  return result
}

function encodeWav(samples: Float32Array, sampleRate: number): ArrayBuffer {
  const bytesPerSample = 2
  const blockAlign = bytesPerSample
  const buffer = new ArrayBuffer(44 + samples.length * bytesPerSample)
  const view = new DataView(buffer)

  writeString(view, 0, 'RIFF')
  view.setUint32(4, 36 + samples.length * bytesPerSample, true)
  writeString(view, 8, 'WAVE')
  writeString(view, 12, 'fmt ')
  view.setUint32(16, 16, true)
  view.setUint16(20, 1, true)
  view.setUint16(22, 1, true)
  view.setUint32(24, sampleRate, true)
  view.setUint32(28, sampleRate * blockAlign, true)
  view.setUint16(32, blockAlign, true)
  view.setUint16(34, 16, true)
  writeString(view, 36, 'data')
  view.setUint32(40, samples.length * bytesPerSample, true)

  let offset = 44
  for (let i = 0; i < samples.length; i += 1) {
    const sample = Math.max(-1, Math.min(1, samples[i]))
    view.setInt16(offset, sample < 0 ? sample * 0x8000 : sample * 0x7fff, true)
    offset += 2
  }

  return buffer
}

function writeString(view: DataView, offset: number, value: string) {
  for (let i = 0; i < value.length; i += 1) {
    view.setUint8(offset + i, value.charCodeAt(i))
  }
}
