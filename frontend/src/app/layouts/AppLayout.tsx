import { useEffect, useRef, useState } from "react";
import type { ReactNode } from "react";
import { Building2, ChevronDown, ChevronRight, Headset, LogIn, Menu, ShieldCheck } from "lucide-react";
import { Link, useLocation } from "react-router-dom";
import { AgentSidebar } from "@/app/layouts/AgentSidebar";
import type { AuthState } from "@/app/types";
import type { Assistant } from "@/shared/types/customer-service";
import { useFocusScope } from "@/shared/lib/useFocusScope";

type AppLayoutProps = {
    authState: AuthState;
    assistants: Assistant[];
    assistantId: string;
    loginPending: boolean;
    localLoginAvailable: boolean;
    onAssistantChange: (assistantId: string) => void;
    onLogin: () => void;
    children: ReactNode;
};
const pageTitles: Record<string, string> = {
    "/b/inbox": "在线接待",
    "/b/followups": "邮件跟进",
    "/b/history": "已完成接待",
    "/b/records": "会话记录",
    "/b/settings": "分组与营业时间",
};
export function AppLayout({
    authState,
    assistants,
    assistantId,
    loginPending,
    localLoginAvailable,
    onAssistantChange,
    onLogin,
    children,
}: AppLayoutProps) {
    const { pathname } = useLocation();
    const isAgent = pathname.startsWith("/b/");
    const [mobileNav, setMobileNav] = useState(false);
    const navigation = useRef<HTMLDivElement>(null);
    useFocusScope(navigation, mobileNav && isAgent, () => setMobileNav(false));
    useEffect(() => {
        const desktop = window.matchMedia?.("(min-width: 901px)");
        if (!desktop) return;
        const closeOnDesktop = () => {
            if (desktop.matches) setMobileNav(false);
        };
        desktop.addEventListener("change", closeOnDesktop);
        return () => desktop.removeEventListener("change", closeOnDesktop);
    }, []);
    return (
        <div className={isAgent ? "app-shell app-shell--agent" : "app-shell app-shell--visitor"}>
            <a className="skip-link" href="#main-content">
                跳到主要内容
            </a>
            {isAgent && (
                <>
                    {mobileNav && (
                        <div className="navigation-backdrop" onClick={() => setMobileNav(false)} aria-hidden="true" />
                    )}
                    <div
                        ref={navigation}
                        className={`navigation-container ${mobileNav ? "is-open" : ""}`}
                        role={mobileNav ? "dialog" : undefined}
                        aria-modal={mobileNav || undefined}
                        aria-label={mobileNav ? "工作台导航" : undefined}
                    >
                        <AgentSidebar onNavigate={() => setMobileNav(false)} />
                    </div>
                </>
            )}
            <div className="app-main">
                <header className="topbar">
                    {isAgent ? (
                        <>
                            <button
                                className="icon-button mobile-menu"
                                type="button"
                                aria-label="打开导航"
                                aria-expanded={mobileNav}
                                aria-controls="workspace-navigation"
                                onClick={() => setMobileNav(true)}
                            >
                                <Menu size={21} />
                            </button>
                            <div className="topbar-breadcrumb">
                                <span>客服工作台</span>
                                <ChevronRight size={14} />
                                <strong>{pageTitles[pathname] || "客服工作台"}</strong>
                            </div>
                        </>
                    ) : (
                        <Link to="/c/chat" className="brand-lockup" aria-label="AI 客服首页">
                            <span className="brand-mark">
                                <Headset size={21} />
                            </span>
                            <span className="brand-name">
                                ServiceDesk<small>在线咨询</small>
                            </span>
                        </Link>
                    )}
                    <div className="topbar-actions">
                        {authState === "signed-in" && assistants.length > 0 && (
                            <label className="assistant-picker">
                                <Building2 size={16} />
                                <select
                                    aria-label="切换助手"
                                    value={assistantId}
                                    onChange={(event) => onAssistantChange(event.target.value)}
                                >
                                    {assistants.map((assistant) => {
                                        const id = assistant.assistantConfigId || assistant.configId || assistant.id;
                                        return (
                                            <option key={id} value={id}>
                                                {assistant.name}
                                            </option>
                                        );
                                    })}
                                </select>
                                <ChevronDown size={14} />
                            </label>
                        )}
                        {authState === "signed-in" ? (
                            <span className="secure-session">
                                <ShieldCheck size={16} />
                                <span>安全会话</span>
                            </span>
                        ) : (
                            <button
                                className="button button--quiet"
                                type="button"
                                onClick={onLogin}
                                disabled={loginPending}
                            >
                                <LogIn size={16} />
                                {loginPending ? (localLoginAvailable ? "正在登录" : "正在跳转") : localLoginAvailable ? "本地测试登录" : "统一登录"}
                            </button>
                        )}
                    </div>
                </header>
                <div id="main-content" tabIndex={-1}>
                    {children}
                </div>
            </div>
        </div>
    );
}
