namespace WebGl.Renderer;

/// <summary>
/// What the frame being drawn has spent on pictures of new characters, and whether any had to wait. Held by the renderer
/// and by the colour-glyph atlas, which both make pictures. All on the browser's one thread. Also what the last frame
/// took apart from its pictures, which is what the next one may spend on them.
/// </summary>
internal sealed class FrameGlyphs
{
    /// <summary>The clock the pictures are timed by. A test sets its own.</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Whether pictures are timed: only for a host that can take another frame. Else no clock is read.</summary>
    public bool Timed { get; set; }

    /// <summary>The time this frame has spent making pictures.</summary>
    public TimeSpan Spent { get; private set; }

    /// <summary>Whether this frame has made the picture of an outline glyph. An emoji's does not count, so a text whose
    /// emoji use up the time in every frame still gets one more letter in each.</summary>
    public bool MadeOne { get; set; }

    /// <summary>Whether a character was left for a later frame.</summary>
    public bool Waiting { get; set; }

    /// <summary>Whether the atlas had no room for a picture in this frame. It wipes itself when the next one starts.</summary>
    public bool NoRoom { get; set; }

    /// <summary>What the last frame took from <see cref="Start"/> to <see cref="End"/> without its pictures. Zero unless
    /// that frame and the one before it both left characters waiting.</summary>
    public TimeSpan Rest { get; private set; }

    // When this frame started, for one that is measured.
    private long? _began;

    public void Start()
    {
        // Measured only while a text is coming in: any other frame reads no clock here. A frame before that waited for
        // nothing and had no End, because it was given up half way, leaves no figure either.
        if (!Waiting) Rest = TimeSpan.Zero;
        _began = Timed && Waiting ? Clock.GetTimestamp() : null;
        Spent = TimeSpan.Zero;
        MadeOne = Waiting = NoRoom = false;
    }

    /// <summary>The frame is done. With nothing left waiting, the next new text starts with no figure.</summary>
    public void End()
    {
        if (!Waiting) Rest = TimeSpan.Zero;
        else if (_began is { } began) Rest = Clock.GetElapsedTime(began) - Spent;
        _began = null;
    }

    /// <summary>Nothing waits and nothing is measured: for a host that stops taking another frame.</summary>
    public void Forget()
    {
        Waiting = false;
        Rest = TimeSpan.Zero;
        _began = null;
    }

    /// <summary>Call before making a picture, and hand the result to <see cref="Stop"/> after.</summary>
    public long Begin() => Timed ? Clock.GetTimestamp() : 0;

    public void Stop(long began)
    {
        if (Timed) Spent += Clock.GetElapsedTime(began);
    }
}
