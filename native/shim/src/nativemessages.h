#pragma once

#ifdef __WXMSW__

#include <wx/msw/wrapwin.h>

#include <memory>

namespace wxk {

// An answer of the shim's own to a window's messages, which the application's handlers come before.
class OwnAnswer {
public:
	virtual ~OwnAnswer() = default;

	// Returns whether result is the answer. The control gets the message otherwise, and WM_NCDESTROY always.
	virtual bool Answer(HWND hwnd, UINT message, WPARAM wParam, LPARAM lParam, LRESULT& result) = 0;
};

// Null for none. A window has one at most, and deletes it as it's destroyed.
OwnAnswer* GetOwnAnswer(wxWindow* window);
bool SetOwnAnswer(wxWindow* window, std::unique_ptr<OwnAnswer> answer);

} // namespace wxk

#endif
