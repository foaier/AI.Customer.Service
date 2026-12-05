import { ArrowRight, Check, CircleHelp, LogIn, ShieldCheck } from "lucide-react";

type AuthPanelProps = {
    kind: "sign-in" | "no-assistant";
    localLoginAvailable?: boolean;
    message?: string;
    onRetry: () => void;
};

export function AuthPanel({ kind, localLoginAvailable = false, message, onRetry }: AuthPanelProps) {
    const needsSignIn = kind === "sign-in";

    return (
        <main className="auth-screen">
            <div className="auth-panel">
                <div className={needsSignIn ? "auth-icon" : "auth-icon auth-icon--amber"}>
                    {needsSignIn ? <ShieldCheck size={23} /> : <CircleHelp size={23} />}
                </div>
                <p className="eyebrow">ServiceDesk · 客户服务中心</p>
                <h1>{needsSignIn ? "登录客服工作台" : "暂时没有可用助手"}</h1>
                <p>
                    {needsSignIn
                        ? localLoginAvailable
                            ? "此 Docker 开发环境使用固定的本地测试身份，不会连接组织登录平台。"
                            : "使用组织账号登录，集中处理客户咨询与邮件跟进。"
                        : "请先在服务端助手注册表中配置客服助手。"}
                </p>
                {message && (
                    <p className="inline-error" role="alert">
                        {message}
                    </p>
                )}
                <button
                    className={needsSignIn ? "button button--primary" : "button button--quiet"}
                    type="button"
                    onClick={onRetry}
                >
                    {needsSignIn ? <LogIn size={16} /> : <Check size={16} />}
                    {needsSignIn ? (localLoginAvailable ? "本地测试登录" : "使用统一账号登录") : "重新检查"}
                    {needsSignIn && <ArrowRight size={15} />}
                </button>
            </div>
        </main>
    );
}
