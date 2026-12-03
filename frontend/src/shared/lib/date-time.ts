/**
 * 为日期时间输入附上浏览器当地偏移，保留用户选择的时分和对应瞬间。
 */
export function withLocalOffset(value: string): string {
    const offset = -new Date(value).getTimezoneOffset();
    const hours = String(Math.floor(Math.abs(offset) / 60)).padStart(2, "0");
    const minutes = String(Math.abs(offset) % 60).padStart(2, "0");
    return `${value}${offset >= 0 ? "+" : "-"}${hours}:${minutes}`;
}
