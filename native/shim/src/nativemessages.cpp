#include "shim.h"

#ifdef __WXMSW__

#include "nativemessages.h"

#include <commctrl.h>
#include <wx/tracker.h>

#pragma comment(lib, "comctl32.lib")

namespace {

class Subclass;

} // namespace

struct wxk_MessageHandler {
	// Null once the handler is removed or the window is gone, after which it's never called.
	Subclass* subclass;
	UINT message;
	wxk_MessageCallback callback;
	void* userdata;
	wxk_Callback onFree;

	~wxk_MessageHandler() {
		if (onFree != nullptr) onFree(userdata);
	}
};

namespace {

constexpr UINT_PTR SubclassId = 0x77786b6d;

// The shim's one subclass of a window. It goes at WM_NCDESTROY, or with the wxWindow: wxWidgets
// takes a control's subclasses off before it recreates it, so the old window's WM_NCDESTROY never comes.
class Subclass final : public wxTrackerNode {
public:
	static Subclass* Find(HWND hwnd) {
		DWORD_PTR data = 0;
		return GetWindowSubclass(hwnd, Procedure, SubclassId, &data) ? reinterpret_cast<Subclass*>(data) : nullptr;
	}

	static Subclass* FindOrMake(wxWindow* window) {
		HWND hwnd = static_cast<HWND>(window->GetHWND());
		if (hwnd == nullptr) return nullptr;
		if (Subclass* found = Find(hwnd)) return found;
		std::shared_ptr<Subclass> made(new Subclass(window, hwnd));
		if (!SetWindowSubclass(hwnd, Procedure, SubclassId, reinterpret_cast<DWORD_PTR>(made.get()))) return nullptr;
		window->AddNode(made.get());
		made->_self = made;
		return made.get();
	}

	wxk::OwnAnswer* Own() const { return _own.get(); }

	void SetOwn(std::unique_ptr<wxk::OwnAnswer> own) { _own = std::move(own); }

	wxk_MessageHandler* Add(UINT message, wxk_MessageCallback callback, void* userdata, wxk_Callback onFree) {
		auto handler = std::make_shared<wxk_MessageHandler>(wxk_MessageHandler{this, message, callback, userdata, nullptr});
		_handlers.push_back(handler);
		// Only once the window holds the handler does freeing it become its job.
		handler->onFree = onFree;
		return handler.get();
	}

	void Remove(wxk_MessageHandler* handler) {
		handler->subclass = nullptr;
		std::erase_if(_handlers, [&](const auto& held) { return held.get() == handler; });
	}

	void OnObjectDestroy() override { Release(); }

private:
	Subclass(wxWindow* window, HWND hwnd) : _window(window), _hwnd(hwnd) {}

	static LRESULT CALLBACK Procedure(HWND hwnd, UINT message, WPARAM wParam, LPARAM lParam, UINT_PTR, DWORD_PTR data) {
		// A handler can destroy the window, so this keeps the subclass until it returns.
		const std::shared_ptr<Subclass> subclass = reinterpret_cast<Subclass*>(data)->_self;
		LRESULT result = 0;
		const bool answered = subclass->Answer(message, wParam, lParam, result);
		if (message == WM_NCDESTROY) {
			subclass->_window->RemoveNode(subclass.get());
			subclass->Release();
		} else if (answered) {
			return result;
		}
		return DefSubclassProc(hwnd, message, wParam, lParam);
	}

	bool Answer(UINT message, WPARAM wParam, LPARAM lParam, LRESULT& result) {
		if (wxk::Guard(false, [&] { return CallHandlers(message, wParam, lParam, result); })) return true;
		// A handler destroyed the window, so no control is left to get the message.
		if (_self == nullptr) return true;
		return _own != nullptr && _own->Answer(_hwnd, message, wParam, lParam, result);
	}

	bool CallHandlers(UINT message, WPARAM wParam, LPARAM lParam, LRESULT& result) {
		// A copy, since a handler can add and remove handlers, and send the window the same message.
		std::vector<std::shared_ptr<wxk_MessageHandler>> handlers;
		for (const auto& handler : _handlers) {
			if (handler->message == message) handlers.push_back(handler);
		}
		for (const auto& handler : handlers) {
			if (handler->subclass == nullptr) continue;
			intptr_t answer = 0;
			if (handler->callback(handler->userdata, static_cast<intptr_t>(wParam), lParam, &answer) == 0) continue;
			// It can be watched but not handled, since the control and the shim clean up then.
			if (message == WM_NCDESTROY) continue;
			result = answer;
			return true;
		}
		return false;
	}

	void Release() {
		const std::shared_ptr<Subclass> self = std::move(_self);
		if (Find(_hwnd) == this) RemoveWindowSubclass(_hwnd, Procedure, SubclassId);
		for (const auto& handler : _handlers) handler->subclass = nullptr;
		_handlers.clear();
	}

	wxWindow* _window;
	HWND _hwnd;
	std::shared_ptr<Subclass> _self;
	std::vector<std::shared_ptr<wxk_MessageHandler>> _handlers;
	std::unique_ptr<wxk::OwnAnswer> _own;
};

} // namespace

wxk::OwnAnswer* wxk::GetOwnAnswer(wxWindow* window) {
	const Subclass* subclass = Subclass::Find(static_cast<HWND>(window->GetHWND()));
	return subclass != nullptr ? subclass->Own() : nullptr;
}

bool wxk::SetOwnAnswer(wxWindow* window, std::unique_ptr<OwnAnswer> answer) {
	Subclass* subclass = Subclass::FindOrMake(window);
	if (subclass == nullptr) return false;
	subclass->SetOwn(std::move(answer));
	return true;
}

WXK_FUNCTION(wxk_MessageHandler*) wxk_Window_AddMessageHandler(wxk_Window* window, uint32_t message, wxk_MessageCallback callback, void* userdata, wxk_Callback onFree) noexcept {
	return wxk::Guard<wxk_MessageHandler*>(nullptr, [&]() -> wxk_MessageHandler* {
		Subclass* subclass = Subclass::FindOrMake(wxk::Unwrap(window));
		return subclass != nullptr ? subclass->Add(message, callback, userdata, onFree) : nullptr;
	});
}

WXK_FUNCTION(void) wxk_MessageHandler_Remove(wxk_MessageHandler* handler) noexcept {
	wxk::Guard([&] {
		if (handler->subclass != nullptr) handler->subclass->Remove(handler);
	});
}

#else

WXK_FUNCTION(wxk_MessageHandler*) wxk_Window_AddMessageHandler(wxk_Window*, uint32_t, wxk_MessageCallback, void*, wxk_Callback) noexcept {
	return nullptr;
}

WXK_FUNCTION(void) wxk_MessageHandler_Remove(wxk_MessageHandler*) noexcept {
}

#endif
