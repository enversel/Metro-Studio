// Minimal declarations for the game-provided UI modules this mod
// uses. The full generated declarations come with the official UI
// template (`npx create-csii-ui-mod update`); keep this file in sync
// with actual usage only.
declare module "cs2/modding" {
  import { ComponentType } from "react";
  export type AppendHookTargets =
    | "Menu" | "Editor" | "Game" | "GameTopLeft" | "GameTopRight"
    | "GameBottomRight" | "UniversalModMenu";
  export type ModuleRegistry = {
    append(
      target: AppendHookTargets,
      appendedComponent: ComponentType<{}> | (() => JSX.Element),
      index?: number,
    ): void;
  };
  export type ModRegistrar = (moduleRegistry: ModuleRegistry) => void;
}

declare module "cs2/api" {
  export interface ValueBinding<T> {
    readonly value: T;
  }
  export function bindValue<T>(
    group: string,
    name: string,
    fallbackValue?: T,
  ): ValueBinding<T>;
  export function trigger(group: string, name: string, ...args: any[]): void;
  export function useValue<V>(binding: ValueBinding<V>): V;
}

declare module "cs2/l10n" {
  export interface Localization {
    translate(id: string, fallback?: string | null): string | null;
  }
  export function useLocalization(): Localization;
}

declare module "cs2/ui" {
  export interface FloatingButtonProps {
    src?: string;
    selected?: boolean;
    disabled?: boolean;
    tooltipLabel?: string;
    onSelect?: () => void;
    style?: React.CSSProperties;
    className?: string;
  }
  export const FloatingButton: (
    props: FloatingButtonProps,
  ) => JSX.Element;
}

declare module "*.png" {
  const src: string;
  export default src;
}
declare module "*.svg" {
  const src: string;
  export default src;
}
declare module "*.module.css" {
  const classes: { [key: string]: string };
  export default classes;
}
