using System;
using System.Collections.Generic;
using System.Linq;
using QuickMail.Helpers;
using static QuickMail.Helpers.FocusRequestKind;

namespace QuickMail.Tests;

/// <summary>
/// A focus director (#1555) on a window that is only a few variables, and the calls a real window makes at each event,
/// so that a test reads as what the user did.
/// </summary>
public abstract class FocusDirectorHarness
{
    protected sealed class FakeWindow : IFocusSurface
    {
        public bool IsActive { get; set; } = true;
        public Pane Where { get; set; } = Pane.List;
        public HashSet<Pane> Showing { get; } = [.. Enum.GetValues<Pane>().Where(p => p != Pane.Nowhere)];
        public HashSet<Pane> Refusing { get; } = [];
        /// <summary>The panes focus went into, in order.</summary>
        public List<Pane> Entered { get; } = [];
        /// <summary>The request each of those was for.</summary>
        public List<FocusRequest> EnteredFor { get; } = [];
        /// <summary>The page takes several turns to take focus: the test says when it has.</summary>
        public bool BodyArrivesLater { get; set; }
        /// <summary>What the window says has focus until then.</summary>
        public Pane WhereWhileArriving { get; set; } = Pane.Nowhere;
        /// <summary>The list has focus, and waits for the row to put it on.</summary>
        public bool ListArrivesLater { get; set; }
        public Action? WhileEntering { get; set; }

        public bool IsAvailable(Pane pane) => Showing.Contains(pane);

        public FocusEntry Enter(Pane pane, FocusRequest request)
        {
            if (Refusing.Contains(pane)) return FocusEntry.Refused;
            if (pane == request.Target && request.At?.Invoke() == true)
            {
                Where = pane;
                return FocusEntry.Landed;
            }
            Entered.Add(pane);
            EnteredFor.Add(request);
            var later = (pane == Pane.Body && BodyArrivesLater) || (pane == Pane.List && ListArrivesLater);
            Where = later && pane == Pane.Body ? WhereWhileArriving : pane;
            var act = WhileEntering;
            WhileEntering = null;
            act?.Invoke();
            return later ? FocusEntry.Arriving : FocusEntry.Landed;
        }
    }

    private readonly Dictionary<int, FocusOutcome> _outcomes = [];

    protected FocusDirectorHarness()
    {
        Director = new FocusDirector("Test", Window, Log.Add)
        {
            // Add throws on a second outcome for one request, so every test checks that each finishes once.
            Finished = (request, outcome) => _outcomes.Add(request.Id, outcome),
        };
    }

    protected FakeWindow Window { get; } = new();
    protected List<string> Log { get; } = [];
    protected FocusDirector Director { get; }

    protected FocusOutcome? OutcomeOf(FocusRequest request) =>
        _outcomes.TryGetValue(request.Id, out var outcome) ? outcome : null;

    /// <summary>Enter on a message, and its page starting to load.</summary>
    protected FocusRequest Open(int render = 1)
    {
        var open = Director.Request(Pane.Body, Move, "open", FocusWait.Render);
        StartPage(render);
        return open;
    }

    /// <summary>The page of a message that was asked for starts to load.</summary>
    protected void StartPage(int render) => Director.RenderStarted(render, sameMessage: false);

    /// <summary>The latest page is rendered again, for a change of theme or its pictures.</summary>
    protected void StartPageAgain(int render) => Director.RenderStarted(render, sameMessage: true);

    /// <summary>A menu or the palette opens, and has focus.</summary>
    protected FocusRequest OpenOverlay(Pane returnTo, string reason = "menu")
    {
        var overlay = Director.OverlayOpened(returnTo, reason);
        Window.Where = Pane.Nowhere;
        return overlay;
    }

    protected void CloseOverlay(FocusRequest overlay) => Director.OverlayClosed(overlay);

    /// <summary>Another window of QuickMail's is active.</summary>
    protected void LeaveWindow()
    {
        Window.IsActive = false;
        Director.WindowDeactivated();
    }

    protected void LeaveProgram()
    {
        LeaveWindow();
        Director.LeftProgram();
    }

    /// <summary>The window is active again. <paramref name="beforeTheLaterTurn"/> is what the user does as it is.</summary>
    protected void Activate(Pane returnTo, Action? beforeTheLaterTurn = null)
    {
        Window.IsActive = true;
        Director.Request(returnTo, Return, "activated", FocusWait.Activation);
        beforeTheLaterTurn?.Invoke();
        Director.WindowActivated();
    }

    /// <summary>The page being entered has focus.</summary>
    protected void Land()
    {
        Window.Where = Pane.Body;
        Director.EntryLanded(Window.EnteredFor[^1]);
    }

    /// <summary>The page being entered did not take focus.</summary>
    protected void FailToLand()
    {
        Window.Where = Pane.Nowhere;
        Director.EntryFailed(Window.EnteredFor[^1]);
    }
}
