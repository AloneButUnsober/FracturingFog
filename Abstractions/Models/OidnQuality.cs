// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

namespace FracturingFog.Models
{
    /// <summary>#1470: how hard Intel Open Image Denoise works on a frame. The names
    /// follow OIDN's own filter setting (<c>OIDNQuality</c> in oidn.h,
    /// https://www.openimagedenoise.org). <see cref="Default"/> leaves the filter's
    /// setting alone, so such a frame is byte-identical to one from before the option.</summary>
    public enum OidnQuality
    {
        /// <summary>The library's own default (High in OIDN 2.5).</summary>
        Default,
        /// <summary>The quickest filter, meant for previews.</summary>
        Fast,
        /// <summary>Between the two by name. The CPU filter of OIDN 2.5.1 gives High's
        /// exact pixels here, at High's cost (measured, --oidnprobe).</summary>
        Balanced,
        /// <summary>The best filter, meant for final frames.</summary>
        High,
    }
}
