import { useEffect, useState } from 'react';
import { api } from '../api';
import type { RsiMeta } from '../types';

const MAX_TINT_PIXELS = 512 * 512;

const tintedUrlCache = new Map<string, string>();
const tintedInFlight = new Map<string, Promise<string | null>>();

const rsiMetaCache = new Map<string, RsiMeta | null>();
const rsiInFlight = new Map<string, Promise<RsiMeta | null>>();

export function clearResourceCaches(): void {
  for (const url of tintedUrlCache.values()) {
    if (url.startsWith('blob:')) {
      URL.revokeObjectURL(url);
    }
  }
  tintedUrlCache.clear();
  tintedInFlight.clear();
  rsiMetaCache.clear();
  rsiInFlight.clear();
}

function isNeutralWhite(hex: string | null | undefined): boolean {
  if (!hex) return true;
  const clean = hex.trim().toUpperCase();
  return clean === '#FFFFFF' || clean === '#FFFFFFFF' || clean === '#FFF' || clean === 'WHITE';
}

function parseHexRgba(hex: string): { r: number; g: number; b: number; a: number } | null {
  const clean = hex.trim().replace(/^#/, '');
  if (clean.length === 6) {
    return {
      r: parseInt(clean.slice(0, 2), 16),
      g: parseInt(clean.slice(2, 4), 16),
      b: parseInt(clean.slice(4, 6), 16),
      a: 255,
    };
  }
  if (clean.length === 8) {
    return {
      r: parseInt(clean.slice(0, 2), 16),
      g: parseInt(clean.slice(2, 4), 16),
      b: parseInt(clean.slice(4, 6), 16),
      a: parseInt(clean.slice(6, 8), 16),
    };
  }
  return null;
}

async function computeTintedBlobUrl(resourceUrl: string, modulateHex: string): Promise<string | null> {
  const rgba = parseHexRgba(modulateHex);
  if (!rgba) return resourceUrl;

  return new Promise<string | null>((resolve) => {
    const img = new Image();
    img.crossOrigin = 'anonymous';
    img.onload = () => {
      try {
        const w = img.naturalWidth;
        const h = img.naturalHeight;
        if (w <= 0 || h <= 0 || w * h > MAX_TINT_PIXELS) {
          resolve(resourceUrl);
          return;
        }

        const canvas = document.createElement('canvas');
        canvas.width = w;
        canvas.height = h;
        const ctx = canvas.getContext('2d');
        if (!ctx) {
          resolve(resourceUrl);
          return;
        }

        ctx.drawImage(img, 0, 0);
        const imageData = ctx.getImageData(0, 0, w, h);
        const data = imageData.data;

        const mr = rgba.r / 255;
        const mg = rgba.g / 255;
        const mb = rgba.b / 255;
        const ma = rgba.a / 255;

        for (let i = 0; i < data.length; i += 4) {
          data[i] = Math.round(data[i] * mr);
          data[i + 1] = Math.round(data[i + 1] * mg);
          data[i + 2] = Math.round(data[i + 2] * mb);
          data[i + 3] = Math.round(data[i + 3] * ma);
        }

        ctx.putImageData(imageData, 0, 0);
        canvas.toBlob((blob) => {
          if (!blob) {
            resolve(resourceUrl);
            return;
          }
          resolve(URL.createObjectURL(blob));
        }, 'image/png');
      } catch {
        resolve(resourceUrl);
      }
    };
    img.onerror = () => resolve(null);
    img.src = resourceUrl;
  });
}

export function useTintedTextureUrl(
  texturePath: string | null | undefined,
  modulate: string | null | undefined,
  enabled = true
): string | null {
  const rawUrl = enabled && texturePath ? api.getResourceUrl(texturePath) : null;
  const needsTint = Boolean(rawUrl && modulate && !isNeutralWhite(modulate));
  const cacheKey = needsTint ? `${rawUrl}|${modulate!.trim().toUpperCase()}` : null;

  const [resolvedUrl, setResolvedUrl] = useState<string | null>(() => {
    if (!rawUrl) return null;
    if (!needsTint) return rawUrl;
    return (cacheKey && tintedUrlCache.get(cacheKey)) ?? rawUrl;
  });

  useEffect(() => {
    if (!rawUrl) {
      setResolvedUrl(null);
      return;
    }

    if (!needsTint || !cacheKey || !modulate) {
      setResolvedUrl(rawUrl);
      return;
    }

    const cached = tintedUrlCache.get(cacheKey);
    if (cached) {
      setResolvedUrl(cached);
      return;
    }

    let cancelled = false;
    let promise = tintedInFlight.get(cacheKey);
    if (!promise) {
      promise = computeTintedBlobUrl(rawUrl, modulate).then((res) => {
        tintedInFlight.delete(cacheKey);
        if (res) tintedUrlCache.set(cacheKey, res);
        return res;
      });
      tintedInFlight.set(cacheKey, promise);
    }

    promise.then((res) => {
      if (!cancelled) {
        setResolvedUrl(res ?? rawUrl);
      }
    });

    return () => {
      cancelled = true;
    };
  }, [rawUrl, needsTint, cacheKey, modulate]);

  return resolvedUrl;
}

export function useRsiMeta(
  rsiPath: string | null | undefined,
  state?: string | null,
  enabled = true
): RsiMeta | null {
  const key = enabled && rsiPath ? `${rsiPath}|${state ?? ''}` : null;

  const [meta, setMeta] = useState<RsiMeta | null>(() =>
    key && rsiMetaCache.has(key) ? (rsiMetaCache.get(key) ?? null) : null
  );

  useEffect(() => {
    if (!enabled || !rsiPath || !key) {
      setMeta(null);
      return;
    }

    if (rsiMetaCache.has(key)) {
      setMeta(rsiMetaCache.get(key) ?? null);
      return;
    }

    let cancelled = false;
    let promise = rsiInFlight.get(key);
    if (!promise) {
      promise = api
        .getRsiMeta(rsiPath, state ?? undefined)
        .then((res) => {
          rsiInFlight.delete(key);
          rsiMetaCache.set(key, res);
          return res;
        })
        .catch(() => {
          rsiInFlight.delete(key);
          rsiMetaCache.set(key, null);
          return null;
        });
      rsiInFlight.set(key, promise);
    }

    promise.then((res) => {
      if (!cancelled) setMeta(res);
    });

    return () => {
      cancelled = true;
    };
  }, [enabled, rsiPath, state, key]);

  return meta;
}