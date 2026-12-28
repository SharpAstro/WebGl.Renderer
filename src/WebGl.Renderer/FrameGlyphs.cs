namespace WebGl.Renderer;

/// <summary>
/// What the frame being drawn has spent on pictures of new characters, and whether any had to wait. Held by the renderer
/// and by the colour-glyph atlas, which both make pictures. All on the browser's one thread.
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

    public void Start()
    {
        Spent = TimeSpan.Zero;
        MadeOne = Waiting = NoRoom = false;
    }

    /// <summary>Call before making a picture, and hand the result to <see cref="Stop"/> after.</summary>
    public long Begin() => Timed ? Clock.GetTimestamp() : 0;

    public void Stop(long began)
    {
        if (Timed) Spent += Clock.GetElapsedTime(began);
    }
}
