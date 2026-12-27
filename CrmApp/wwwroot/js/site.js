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
            assistantStatus.textContent = result.aiEnabled ? "NEXO AI · Neon AI Gateway · conversation saved" : "Secure PostgreSQL fallback · AI temporarily unavailable";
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
