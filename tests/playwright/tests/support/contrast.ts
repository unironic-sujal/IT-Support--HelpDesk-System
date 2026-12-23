import { Page } from '@playwright/test';

/**
 * Text on the page that is too faint for WCAG AA: under 4.5 to 1, or under 3 to 1 for large text and icons. Each colour is painted on
 * a canvas first, so any way of writing a colour works, and see-through layers are blended as the browser does.
 */
export async function faintText(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = 1;
    const context = canvas.getContext('2d', { willReadFrequently: true })!;
    const read = (colour: string): number[] => {
      context.clearRect(0, 0, 1, 1);
      context.fillStyle = colour;
      context.fillRect(0, 0, 1, 1);
      const [r, g, b, a] = context.getImageData(0, 0, 1, 1).data;
      return [r, g, b, a / 255];
    };
    const over = (front: number[], back: number[]) => [0, 1, 2].map((i) => front[i] * front[3] + back[i] * (1 - front[3]));
    const luminance = (colour: number[]) => {
      const [r, g, b] = colour.map((value) => (value / 255 <= 0.04045 ? value / 255 / 12.92 : ((value / 255 + 0.055) / 1.055) ** 2.4));
      return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    };
    const behind = (start: Element): number[] => {
      const layers: number[][] = [];
      for (let element: Element | null = start; element; element = element.parentElement) {
        const layer = read(getComputedStyle(element).backgroundColor);
        layers.push(layer);
        if (layer[3] === 1) break;
      }
      return layers.reduceRight((back, layer) => over(layer, back), [255, 255, 255]);
    };

    const faint = new Set<string>();
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    while (walker.nextNode()) {
      const words = walker.currentNode.textContent!.trim();
      const element = walker.currentNode.parentElement!;
      if (!words || element.closest('[disabled], .sr-only, option') || !element.checkVisibility({ opacityProperty: true, visibilityProperty: true })) {
        continue;
      }

      const style = getComputedStyle(element);
      const back = behind(element);
      const front = over(read(element instanceof SVGElement ? style.fill : style.color), back);
      const [light, dark] = [luminance(front), luminance(back)].sort((a, b) => b - a);
      const ratio = (light + 0.05) / (dark + 0.05);
      const big = element.classList.contains('material-symbols-outlined') || parseFloat(style.fontSize) >= 24;
      if (ratio < (big ? 3 : 4.5)) {
        faint.add(`"${words.slice(0, 40)}" ${ratio.toFixed(2)} to 1`);
      }
    }
    return [...faint];
  });
}
