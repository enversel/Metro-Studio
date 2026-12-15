import { useLocalization } from "cs2/l10n";

/**
 * UI texts live in Lang/*.json and are registered by C# under the
 * "MetroStudio." prefix. Fallbacks keep the UI readable if a
 * translation is missing.
 */
export const useText = () => {
  const { translate } = useLocalization();
  return (key: string, fallback: string, value?: number, value2?: number, value3?: number | string) => {
    let text = translate("MetroStudio." + key, fallback) ?? fallback;
    if (value !== undefined) text = text.replace("{0}", String(value));
    if (value2 !== undefined) text = text.replace("{1}", String(value2));
    if (value3 !== undefined) text = text.replace("{2}", String(value3));
    return text;
  };
};
