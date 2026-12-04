import { ArrowUpRight, FileSpreadsheet, Headset, History, Inbox, MessageCircle, Settings2, X } from "lucide-react";
import { Link, NavLink } from "react-router-dom";

export function AgentSidebar({ onNavigate }: { onNavigate: () => void }) {
    return (
        <aside className="agent-sidebar" id="workspace-navigation">
            <Link className="sidebar-brand" to="/b/inbox" onClick={onNavigate}>
                <span className="sidebar-brand-mark">
                    <Headset size={23} strokeWidth={1.8} />
                </span>
                <span>ServiceDesk<small>客户服务中心</small></span>
            </Link>
            <button className="icon-button sidebar-close" type="button" aria-label="关闭导航" onClick={onNavigate}>
                <X size={20} />
            </button>
            <div className="sidebar-section-label">工作台</div>
            <nav className="sidebar-nav" aria-label="客服工作台导航">
                <NavLink to="/b/inbox" end onClick={onNavigate}>
                    <Inbox size={19} />
                    <span>在线接待</span>
                </NavLink>
                <NavLink to="/b/followups" onClick={onNavigate}>
                    <MessageCircle size={19} />
                    <span>邮件跟进</span>
                </NavLink>
                <NavLink to="/b/history" onClick={onNavigate}>
                    <History size={19} />
                    <span>已完成接待</span>
                </NavLink>
                <NavLink to="/b/records" onClick={onNavigate}>
                    <FileSpreadsheet size={19} />
                    <span>会话记录</span>
                </NavLink>
            </nav>
            <div className="sidebar-section-label sidebar-section-label--spaced">管理</div>
            <nav className="sidebar-nav" aria-label="客服工作台管理">
                <NavLink to="/b/settings" onClick={onNavigate}>
                    <Settings2 size={19} />
                    <span>分组与营业时间</span>
                </NavLink>
            </nav>
            <div className="sidebar-bottom">
                <Link to="/c/chat" className="switch-role" onClick={onNavigate}>
                    <MessageCircle size={17} />
                    <span>打开访客咨询端</span>
                    <ArrowUpRight size={16} />
                </Link>
                <div className="sidebar-profile">
                    <span className="profile-avatar"><Headset size={17} /></span>
                    <span>
                        客服工作台<small>组织统一身份认证</small>
                    </span>
                </div>
            </div>
        </aside>
    );
}
