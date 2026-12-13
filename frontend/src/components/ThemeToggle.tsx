import { useEffect, useState } from 'react';
import { applyTheme, readTheme } from '../app/theme';
import { Icon } from './ui';

export function ThemeToggle() {
  const [theme, setTheme] = useState(readTheme);
  useEffect(() => { document.documentElement.dataset.theme = theme; }, [theme]);
  const next = theme === 'light' ? 'dark' : 'light';
  return <button className="theme-toggle icon-button" aria-label={`Switch to ${next} theme`} onClick={() => { applyTheme(next); setTheme(next); }} title={`Switch to ${next} theme`}><Icon name={theme === 'light' ? 'moon' : 'sun'} size={18}/></button>;
}
