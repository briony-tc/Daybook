import { mount } from 'svelte'
import '@fontsource-variable/shantell-sans/wght.css'
import './app.css'
import App from './App.svelte'

// Keep right-click for pasting and spelling, but hide the browser's menu elsewhere.
addEventListener('contextmenu', (e) => {
  if (!(e.target as Element).closest('input, textarea')) e.preventDefault()
})

mount(App, { target: document.getElementById('app')! })
