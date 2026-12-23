#include "xrcstate.h"

#include "shim.h"

namespace wxk {

bool xrcInitialized = false;

} // namespace wxk

// Every application calls this, so it can't be in xrc.cpp, which would link all the XRC handlers.
WXK_FUNCTION(void) wxk_XmlResource_Forget(void) noexcept {
	wxk::xrcInitialized = false;
}
