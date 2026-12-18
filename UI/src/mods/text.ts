import { bindValue, useValue } from "cs2/api";
import { useLocalization } from "cs2/l10n";
import { formatGameText, stationCountForm } from "./locale-format";

const activeLocale$ = bindValue<string>("app", "activeLocale", "en-US");

/** UI texts live in Lang/*.json under the MetroStudio prefix. */
export const useText = () => {
  const { translate } = useLocalization();
  const locale = useValue(activeLocale$) || "en-US";
  return (key: string, fallback: string, ...values: (number | string | undefined)[]) => {
    const form = (key === "overlay.platforms" || key === "overlay.exits") && typeof values[0] === "number"
      ? stationCountForm(values[0], locale)
      : "";
    const base = translate("MetroStudio." + key, fallback) ?? fallback;
    const text = form ? translate("MetroStudio." + key + "." + form, base) ?? base : base;
    return formatGameText(text, locale, values);
  };
};
