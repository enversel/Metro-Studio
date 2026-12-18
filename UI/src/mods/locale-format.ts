// Cohtml builds differ in their Intl support. Keep the numeric hints usable
// even when the engine has no locale data for the selected game language.
const commaDecimal = /^(de|es|fr|pl|pt|ru)(-|$)/i;
const numberFormatters = new Map<string, Intl.NumberFormat | null>();

export const formatGameNumber = (value: number, locale: string): string => {
  let formatter = numberFormatters.get(locale);
  if (formatter === undefined) {
    try {
      formatter = Intl.NumberFormat.supportedLocalesOf([locale]).length > 0
        ? new Intl.NumberFormat(locale, { useGrouping: false, maximumFractionDigits: 3 })
        : null;
    } catch {
      formatter = null;
    }
    numberFormatters.set(locale, formatter);
  }
  return formatter
    ? formatter.format(value)
    : commaDecimal.test(locale) ? String(value).replace(".", ",") : String(value);
};

// Polish and Russian have different singular rules above 20. Handle counts
// directly so they do not depend on Intl.PluralRules support in Cohtml.
export const stationCountForm = (value: number, locale: string): "one" | "few" | "many" | "" => {
  const lang = locale.toLowerCase().split("-")[0];
  if (lang !== "pl" && lang !== "ru") return "";
  if (!Number.isInteger(value)) return "many"; // Station counts are integers.
  const n = Math.abs(value);
  const last = n % 10;
  const lastTwo = n % 100;
  if (lang === "pl" ? n === 1 : last === 1 && lastTwo !== 11) return "one";
  if (last >= 2 && last <= 4 && (lastTwo < 12 || lastTwo > 14)) return "few";
  return "many";
};

export const formatGameText = (
  format: string, locale: string, values: (number | string | undefined)[],
): string => format.replace(/\{(\d+)\}/g, (placeholder, index) => {
  const value = values[Number(index)];
  return typeof value === "number" ? formatGameNumber(value, locale) : value ?? placeholder;
});
