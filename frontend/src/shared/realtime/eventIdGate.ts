const MAX_REMEMBERED_EVENT_IDS = 2048;

/**
 * 创建有界的实时事件 ID 去重器，避免 RabbitMQ 至少一次投递触发重复页面刷新。
 */
export function createRealtimeEventIdGate(): (eventId: unknown) => boolean {
    const seen = new Set<string>();
    return (eventId) => {
        if (typeof eventId !== "string" || eventId.length === 0) return true;
        if (seen.has(eventId)) return false;
        seen.add(eventId);
        if (seen.size > MAX_REMEMBERED_EVENT_IDS) {
            const oldest = seen.values().next().value;
            if (oldest) seen.delete(oldest);
        }
        return true;
    };
}
