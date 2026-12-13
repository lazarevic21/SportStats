import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { THEME_KEY, readTheme } from '../app/theme';
import { ThemeToggle } from '../components/ThemeToggle';

function systemTheme(dark: boolean) {
  const matchMedia = vi.fn().mockReturnValue({ matches: dark });
  vi.stubGlobal('matchMedia', matchMedia);
  return matchMedia;
}

beforeEach(() => {
  localStorage.clear();
  document.documentElement.removeAttribute('data-theme');
  systemTheme(false);
});

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  document.documentElement.removeAttribute('data-theme');
});

describe('theme preferences', () => {
  it('switches the document theme and restores the saved preference after remount', () => {
    const first = render(<ThemeToggle />);
    expect(document.documentElement).toHaveAttribute('data-theme', 'light');
    expect(localStorage.getItem(THEME_KEY)).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Switch to dark theme' }));
    expect(document.documentElement).toHaveAttribute('data-theme', 'dark');
    expect(localStorage.getItem(THEME_KEY)).toBe('dark');
    first.unmount();

    render(<ThemeToggle />);
    expect(document.documentElement).toHaveAttribute('data-theme', 'dark');
    fireEvent.click(screen.getByRole('button', { name: 'Switch to light theme' }));
    expect(document.documentElement).toHaveAttribute('data-theme', 'light');
    expect(localStorage.getItem(THEME_KEY)).toBe('light');
  });

  it.each(['light', 'dark'] as const)('honors the saved %s preference over the system', theme => {
    localStorage.setItem(THEME_KEY, theme);
    systemTheme(theme === 'light');
    expect(readTheme()).toBe(theme);
  });

  it.each(['sepia', '"dark"', '{}', ''])('uses the system preference for invalid saved value %s', value => {
    localStorage.setItem(THEME_KEY, value);
    const matchMedia = systemTheme(true);
    expect(readTheme()).toBe('dark');
    expect(matchMedia).toHaveBeenCalledWith('(prefers-color-scheme: dark)');
  });

  it('uses the system preference when no preference has been saved', () => {
    systemTheme(true);
    expect(readTheme()).toBe('dark');
    systemTheme(false);
    expect(readTheme()).toBe('light');
  });

  it('falls back to light if the system preference API is unavailable or throws', () => {
    vi.stubGlobal('matchMedia', undefined);
    expect(readTheme()).toBe('light');
    vi.stubGlobal('matchMedia', vi.fn(() => { throw new Error('Unavailable'); }));
    expect(readTheme()).toBe('light');
  });

  it('retains system fallback and usable switching when storage access is denied', () => {
    systemTheme(true);
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new DOMException('Denied', 'SecurityError'); });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new DOMException('Full', 'QuotaExceededError'); });
    render(<ThemeToggle />);
    expect(document.documentElement).toHaveAttribute('data-theme', 'dark');
    fireEvent.click(screen.getByRole('button', { name: 'Switch to light theme' }));
    expect(document.documentElement).toHaveAttribute('data-theme', 'light');
    expect(screen.getByRole('button', { name: 'Switch to dark theme' })).toBeInTheDocument();
  });
});
