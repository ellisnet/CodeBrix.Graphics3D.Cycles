// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
// The seam between the scene host (cycles_host.cpp) and the modules built into the same library beside it
// (color_processor.cpp): the calling thread's last error, which cbc_host_error returns. A module that moves into a
// library of its own brings its own definition of this function and its own error query.
#ifndef CODEBRIX_CYCLES_HOST_ERRORS_H
#define CODEBRIX_CYCLES_HOST_ERRORS_H

namespace codebrix_host {
// Copies message (UTF-8, truncated to the error buffer) as the calling thread's last error; an empty message clears it.
void set_thread_error(const char *message) noexcept;
}

#endif
