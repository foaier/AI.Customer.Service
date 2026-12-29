import { request } from "./client";
import type { HumanMessage } from "@/shared/types/customer-service";

type TimelineRead = { afterSeq: number; started: boolean; promise: Promise<HumanMessage[]> };
const reads = new Map<string, TimelineRead>();

/** 串行补齐时间线，合并尚未开始的补读；使用最小水位，保留实时事件之后的一轮新查询。 */
export function readHumanTimeline(path: string, afterSeq = 0): Promise<HumanMessage[]> {
    const previous = reads.get(path);
    if (previous && !previous.started) {
        previous.afterSeq = Math.min(previous.afterSeq, afterSeq);
        return previous.promise;
    }
    const read: TimelineRead = {
        afterSeq,
        started: false,
        promise: Promise.resolve().then(async () => {
            await previous?.promise.catch(() => undefined);
            read.started = true;
            const messages: HumanMessage[] = [];
            let cursor = read.afterSeq;
            while (true) {
                const page = await request<{ messages: HumanMessage[] }>(`${path}?afterSeq=${cursor}&limit=100`);
                const items = page.messages || [];
                messages.push(...items);
                if (items.length < 100) return messages;
                const next = Math.max(...items.map((item) => item.seq));
                if (next <= cursor) throw new Error("消息序号未前进，请重新加载会话。");
                cursor = next;
            }
        }),
    };
    reads.set(path, read);
    void read.promise
        .finally(() => {
            if (reads.get(path) === read) reads.delete(path);
        })
        .catch(() => undefined);
    return read.promise;
}
