import { describe, expect, it } from "vitest";
import { createRealtimeEventIdGate } from "./eventIdGate";

describe("createRealtimeEventIdGate", () => {
    it("suppresses duplicate broker event IDs while allowing later events", () => {
        const accept = createRealtimeEventIdGate();

        expect(accept("event-1")).toBe(true);
        expect(accept("event-1")).toBe(false);
        expect(accept("event-2")).toBe(true);
    });

    it("keeps the remembered set bounded and lets malformed IDs through", () => {
        const accept = createRealtimeEventIdGate();

        expect(accept(null)).toBe(true);
        expect(accept(1)).toBe(true);
        for (let index = 0; index <= 2048; index += 1) {
            expect(accept(`event-${index}`)).toBe(true);
        }
        expect(accept("event-0")).toBe(true);
    });
});
