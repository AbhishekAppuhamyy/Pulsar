import { createRoot } from 'react-dom/client'
import '@fontsource/space-grotesk/latin-500.css'
import '@fontsource/space-grotesk/latin-700.css'
import '@fontsource/jetbrains-mono/latin-400.css'
import './index.css'
import { App } from './App'

createRoot(document.getElementById('root')!).render(<App />)
