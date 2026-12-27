const assistantForm = document.querySelector("#assistantForm");
const assistantHistory = document.querySelector("#assistantHistory");
const assistantStatus = document.querySelector("#assistantStatus");

if (assistantForm && assistantHistory && assistantStatus) {
    const questionInput = assistantForm.querySelector("input[name='Question']");
    const sendButton = assistantForm.querySelector("button[type='submit']");
    const conversationInput = assistantForm.querySelector("input[name='ConversationId']");

    const addMessage = (className, text) => {
        const message = document.createElement("div");
        message.className = `assistant-message ${className}`;
        message.textContent = text;
        assistantHistory.append(message);
        assistantHistory.scrollTop = assistantHistory.scrollHeight;
    };

    const askQuestion = async (question) => {
        if (!question || sendButton.disabled) {
            return;
        }

        addMessage("assistant-user-message", question);
        assistantStatus.textContent = "Checking your authorized CRM data…";
        sendButton.disabled = true;
        try {
            const formData = new FormData(assistantForm);
            formData.set("Question", question);
            const response = await fetch(assistantForm.action, {
                method: "POST",
                body: formData,
                headers: { "X-Requested-With": "XMLHttpRequest" }
            });
            const responseText = await response.text();
            const contentType = response.headers.get("content-type") || "";
            let result = null;
            if (contentType.includes("application/json") && responseText.trim()) {
                try {
                    result = JSON.parse(responseText);
                } catch {
                    throw new Error("NEXO AI returned an incomplete response. Please retry; your question was not lost.");
                }
            }

            if (!response.ok) {
                if (response.status === 401 || response.status === 403 || response.redirected) {
                    throw new Error("Your secure session may have expired. Refresh the page and sign in again.");
                }
                throw new Error(result?.reply || `The assistant request failed (${response.status}).`);
            }
            if (!result || typeof result.reply !== "string" || !result.reply.trim()) {
                throw new Error("NEXO AI returned no readable answer. Please retry.");
            }

            addMessage("assistant-response", result.reply);
            if (conversationInput && result.conversationId) conversationInput.value = result.conversationId;
            assistantStatus.textContent = result.aiEnabled ? "NEXO AI · AI provider connected · conversation saved" : "Secure PostgreSQL fallback · AI temporarily unavailable";
        } catch (error) {
            const message = error instanceof Error ? error.message : "Assistant request failed.";
            addMessage("assistant-error-message", message);
            assistantStatus.textContent = "Assistant unavailable. Please try again.";
        } finally {
            sendButton.disabled = false;
        }
    };

    assistantForm.addEventListener("submit", (event) => {
        event.preventDefault();
        const question = questionInput.value.trim();
        if (question) {
            askQuestion(question);
            questionInput.value = "";
        }
    });

    document.querySelectorAll("[data-assistant-question]").forEach((button) => {
        button.addEventListener("click", () => askQuestion(button.dataset.assistantQuestion));
    });
}

const authPasswordInput = document.querySelector('.auth-field input[type="password"]');
const authPasswordToggle = document.getElementById('passwordToggle');
authPasswordToggle?.addEventListener('click', () => {
    if (!authPasswordInput) return;
    const show = authPasswordInput.type === 'password';
    authPasswordInput.type = show ? 'text' : 'password';
    authPasswordToggle.textContent = show ? '◎' : '◉';
    authPasswordToggle.setAttribute('aria-label', show ? 'Hide password' : 'Show password');
});

document.getElementById('authTheme')?.addEventListener('click', () => {
    document.querySelector('.clubnex-auth')?.classList.toggle('high-contrast');
});


// Cross-session data refresh: the authenticated endpoint exposes only a monotonic
// change-feed version, never CRM rows or member data.
(() => {
    const root = document.querySelector("[data-live-sync]");
    if (!root) return;

    let lastVersion = null;
    let hasUnsavedChanges = false;
    let notice = null;

    const showRefreshNotice = () => {
        if (notice) return;
        notice = document.createElement("div");
        notice.className = "alert alert-info d-flex align-items-center justify-content-between gap-3 m-3";
        notice.setAttribute("role", "status");
        const message = document.createElement("span");
        message.textContent = "New CRM data is available.";
        const refresh = document.createElement("button");
        refresh.type = "button";
        refresh.className = "btn btn-sm btn-primary";
        refresh.textContent = "Refresh now";
        refresh.addEventListener("click", () => window.location.reload());
        notice.append(message, refresh);
        root.prepend(notice);
    };

    document.addEventListener("input", event => {
        if (event.target instanceof HTMLElement && event.target.closest("form")) hasUnsavedChanges = true;
    });
    document.addEventListener("change", event => {
        if (event.target instanceof HTMLElement && event.target.closest("form")) hasUnsavedChanges = true;
    });

    const checkForChanges = async () => {
        if (document.visibilityState !== "visible") return;
        try {
            const response = await fetch("/sync/version", {
                method: "GET",
                credentials: "same-origin",
                cache: "no-store",
                headers: { "Accept": "application/json" }
            });
            if (!response.ok) return;
            const payload = await response.json();
            if (typeof payload.version !== "number") return;
            if (lastVersion === null) {
                lastVersion = payload.version;
                return;
            }
            if (payload.version !== lastVersion) {
                lastVersion = payload.version;
                if (hasUnsavedChanges) showRefreshNotice();
                else window.location.reload();
            }
        } catch {
            // A temporary sync failure must not interrupt normal CRM use.
        }
    };

    checkForChanges();
    window.setInterval(checkForChanges, 12000);
})();
