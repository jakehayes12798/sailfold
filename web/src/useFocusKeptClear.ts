import { useEffect } from 'react';

/**
 * Keeps the control the keyboard is on in sight when content arrives above it. A list that finishes loading moves what is
 * below it without scrolling, which can leave the focused control under the phone's bottom menu. Only a control that was
 * clear just before is scrolled back, so a member who has scrolled away from it is left where they are.
 */
export function useFocusKeptClear() {
  useEffect(() => {
    let clear = false;
    const isClear = (node: Element) => {
      const menu = document.querySelector('.nav');
      const bottom = menu && getComputedStyle(menu).position === 'fixed' ? menu.getBoundingClientRect().top : innerHeight;
      const box = node.getBoundingClientRect();
      return box.top >= 0 && box.bottom <= bottom;
    };
    const note = () => {
      clear = !!document.activeElement && document.activeElement !== document.body && isClear(document.activeElement);
    };
    const moved = new ResizeObserver(() => {
      const node = document.activeElement;
      // The page's own scroll padding keeps the scrolled-to control above the menu.
      if (clear && node?.matches(':focus-visible') && !isClear(node)) node.scrollIntoView({ block: 'nearest' });
      note();
    });
    document.addEventListener('focusin', note);
    addEventListener('scroll', note, { passive: true });
    moved.observe(document.body);
    return () => {
      document.removeEventListener('focusin', note);
      removeEventListener('scroll', note);
      moved.disconnect();
    };
  }, []);
}
