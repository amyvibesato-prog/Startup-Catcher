import { Check, ChevronDown, ChevronUp, GripVertical } from 'lucide-react';
import type { StartupApp } from '../types/startup';
import { AppIcon } from './AppIcon';

interface AppRowProps {
  app: StartupApp;
  index: number;
  total: number;
  isDragging?: boolean;
  isDragOver?: boolean;
  onToggle: (id: string) => void;
  onMoveUp?: () => void;
  onMoveDown?: () => void;
  onDragStart?: (index: number) => void;
  onDragOver?: (index: number) => void;
  onDragLeave?: () => void;
  onDrop?: (index: number) => void;
  onDragEnd?: () => void;
}

export function AppRow({
  app,
  index,
  total,
  isDragging = false,
  isDragOver = false,
  onToggle,
  onMoveUp,
  onMoveDown,
  onDragStart,
  onDragOver,
  onDragLeave,
  onDrop,
  onDragEnd,
}: AppRowProps) {
  const isActive = app.selected;

  return (
    <div
      draggable={Boolean(onDragStart)}
      onDragStart={(e) => {
        e.dataTransfer.effectAllowed = 'move';
        e.dataTransfer.setData('text/plain', String(index));
        onDragStart?.(index);
      }}
      onDragOver={(e) => {
        e.preventDefault();
        e.dataTransfer.dropEffect = 'move';
        onDragOver?.(index);
      }}
      onDragLeave={() => onDragLeave?.()}
      onDrop={(e) => {
        e.preventDefault();
        onDrop?.(index);
      }}
      onDragEnd={() => onDragEnd?.()}
      role="switch"
      tabIndex={0}
      aria-checked={isActive}
      aria-label={`${app.name} (${app.source})`}
      title={app.command ? `${app.name} — ${app.command}` : app.name}
      onClick={() => onToggle(app.id)}
      onKeyDown={(e) => {
        if (e.key === ' ' || e.key === 'Enter') {
          e.preventDefault();
          onToggle(app.id);
        }
      }}
      className={`group flex w-full cursor-pointer items-center justify-between gap-3 rounded-xl px-3.5 py-3 text-left transition-all duration-150 select-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white/60 ${
        isDragging ? 'opacity-45 scale-[0.99]' : ''
      }`}
      style={{
        backgroundColor: isActive ? 'var(--sc-row-active-bg)' : 'var(--sc-row-inactive-bg)',
        border: isDragOver
          ? '1px solid var(--sc-accent)'
          : `1px solid ${isActive ? 'var(--sc-border-active)' : 'var(--sc-border-subtle)'}`,
        boxShadow: isDragOver ? '0 0 0 1px var(--sc-accent)' : undefined,
      }}
    >
      <div className="flex min-w-0 items-center gap-2.5">
        {onDragStart && (
          <span
            title="Перетягни, щоб змінити порядок"
            className="flex h-6 w-4 shrink-0 cursor-grab items-center justify-center opacity-35 transition-opacity duration-150 group-hover:opacity-80 active:cursor-grabbing"
            style={{ color: 'var(--sc-text-muted)' }}
            aria-hidden="true"
          >
            <GripVertical className="h-4 w-4" />
          </span>
        )}

        <span
          className="flex h-7 w-7 shrink-0 items-center justify-center transition-opacity duration-150"
          style={{
            color: isActive ? 'var(--sc-text)' : 'var(--sc-text-dim)',
            opacity: isActive ? 0.96 : 0.62,
          }}
        >
          <AppIcon icon={app.icon} className="h-[22px] w-[22px]" />
        </span>

        <div className="flex min-w-0 flex-wrap items-baseline gap-x-2.5 gap-y-0.5">
          <span
            className="truncate text-[15.5px] font-medium tracking-[-0.01em] transition-colors duration-150"
            style={{
              color: isActive ? 'var(--sc-text)' : 'var(--sc-text-dim)',
            }}
          >
            {app.name}
          </span>
          <span
            className="text-[11.5px] font-normal whitespace-nowrap transition-opacity duration-150"
            style={{
              color: isActive ? 'var(--sc-text-muted)' : 'var(--sc-text-dim)',
              opacity: isActive ? 0.85 : 0.65,
            }}
          >
            · {app.source}
          </span>
        </div>
      </div>

      <div className="flex shrink-0 items-center gap-2">
        {(onMoveUp || onMoveDown) && (
          <div
            className="flex items-center gap-0.5 opacity-45 transition-opacity duration-150 group-hover:opacity-100 focus-within:opacity-100"
            onClick={(e) => e.stopPropagation()}
          >
            <button
              type="button"
              disabled={index <= 0}
              onClick={(e) => {
                e.stopPropagation();
                onMoveUp?.();
              }}
              title="Підняти вище"
              aria-label={`Підняти ${app.name} вище`}
              className="flex h-6 w-6 items-center justify-center rounded-md transition-colors hover:bg-white/10 disabled:opacity-25 disabled:hover:bg-transparent"
              style={{ color: 'var(--sc-text-muted)' }}
            >
              <ChevronUp className="h-3.5 w-3.5" />
            </button>
            <button
              type="button"
              disabled={index >= total - 1}
              onClick={(e) => {
                e.stopPropagation();
                onMoveDown?.();
              }}
              title="Опустити нижче"
              aria-label={`Опустити ${app.name} нижче`}
              className="flex h-6 w-6 items-center justify-center rounded-md transition-colors hover:bg-white/10 disabled:opacity-25 disabled:hover:bg-transparent"
              style={{ color: 'var(--sc-text-muted)' }}
            >
              <ChevronDown className="h-3.5 w-3.5" />
            </button>
          </div>
        )}

        {/* Tactile Windows 11 matte toggle switch matching mockup */}
        <span
          aria-hidden="true"
          className="relative inline-flex h-[26px] w-[48px] shrink-0 items-center rounded-full p-[3px] transition-colors duration-150"
          style={
            isActive
              ? {
                  backgroundColor: 'var(--sc-accent)',
                  border: '1px solid transparent',
                }
              : {
                  backgroundColor: 'var(--sc-switch-off-bg)',
                  border: '1px solid var(--sc-border)',
                }
          }
        >
          <span
            className="flex h-[18px] w-[18px] items-center justify-center rounded-full transition-transform duration-150 ease-out"
            style={
              isActive
                ? {
                    transform: 'translateX(22px)',
                    backgroundColor: 'var(--sc-accent-fg)',
                    color: 'var(--sc-accent)',
                  }
                : {
                    transform: 'translateX(0px)',
                    backgroundColor: 'rgba(255, 255, 255, 0.14)',
                    color: 'transparent',
                  }
            }
          >
            {isActive && <Check className="h-3 w-3 stroke-[3]" />}
          </span>
        </span>
      </div>
    </div>
  );
}
