using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace WinOp.Services.Platform.Uia;

// COM is defined by hand with [GeneratedComInterface] (built-in COM is unusable under AOT).
// Only the vtable order has to match. Unused slots are filled with placeholder methods with no arguments (never called). The order was checked against UIAutomationClient.h
static partial class UiaNative
{
    [LibraryImport("ole32.dll")] public static partial int CoInitializeEx(nint r, uint c);
    [LibraryImport("ole32.dll")] public static partial int CoCreateInstance(in Guid clsid, nint outer, uint ctx, in Guid iid, out nint obj);
}

[GeneratedComInterface, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
partial interface IUIAutomation
{
    int CompareElements(IUIAutomationElement a, IUIAutomationElement b); void _CompareRuntimeIds();
    IUIAutomationElement GetRootElement();
    IUIAutomationElement ElementFromHandle(nint hwnd);
    void _ElementFromPoint(); IUIAutomationElement GetFocusedElement(); void _GetRootElementBuildCache(); void _ElementFromHandleBuildCache();
    void _ElementFromPointBuildCache(); void _GetFocusedElementBuildCache(); void _CreateTreeWalker(); void _ControlViewWalker();
    void _ContentViewWalker(); IUIAutomationTreeWalker get_RawViewWalker(); void _RawViewCondition(); void _ControlViewCondition(); void _ContentViewCondition();
    void _CreateCacheRequest();
    void _CreateTrueCondition();
    void _CreateFalseCondition(); void _CreatePropertyCondition(); void _CreatePropertyConditionEx(); void _CreateAndCondition();
    void _CreateAndConditionFromArray(); void _CreateAndConditionFromNativeArray(); void _CreateOrCondition(); void _CreateOrConditionFromArray();
    void _CreateOrConditionFromNativeArray(); void _CreateNotCondition();
    void _AddAutomationEventHandler(); void _RemoveAutomationEventHandler(); void _AddPropertyChangedEventHandlerNativeArray(); void _AddPropertyChangedEventHandler(); void _RemovePropertyChangedEventHandler();
    void _AddStructureChangedEventHandler(); void _RemoveStructureChangedEventHandler(); void _AddFocusChangedEventHandler(); void _RemoveFocusChangedEventHandler();
    void _RemoveAllEventHandlers();                                                // 39 so far (not counting IUnknown)
    // The remaining 16 of IUIAutomation (IntNativeArrayToSafeArray ... ElementFromIAccessibleBuildCache). Filler to align the position of IUIAutomation2
    void _40(); void _41(); void _42(); void _43(); void _44(); void _45(); void _46(); void _47();
    void _48(); void _49(); void _50(); void _51(); void _52(); void _53(); void _54(); void _55();
}

// Inherits IUIAutomation (55), so our own 6 are the 56th-61st (not counting IUnknown; counting it with 0-based indexing gives 58-63).
// put_AutoSetFocus=57, put_ConnectionTimeout=59, put_TransactionTimeout=61. PreserveSig because the returned HRESULT is needed
[GeneratedComInterface, Guid("34723aff-0c9d-49d0-9896-7ab52df8cd8a")]
partial interface IUIAutomation2 : IUIAutomation
{
    void _get_AutoSetFocus();
    [PreserveSig] int put_AutoSetFocus(int v);
    void _get_ConnectionTimeout();
    [PreserveSig] int put_ConnectionTimeout(int ms);
    void _get_TransactionTimeout();
    [PreserveSig] int put_TransactionTimeout(int ms);
}

[GeneratedComInterface, Guid("4042c624-389c-4afc-a630-9df854a541fc")]
partial interface IUIAutomationTreeWalker
{
    IUIAutomationElement? GetParentElement(IUIAutomationElement e);
    IUIAutomationElement? GetFirstChildElement(IUIAutomationElement e);
    IUIAutomationElement? GetLastChildElement(IUIAutomationElement e);
    IUIAutomationElement? GetNextSiblingElement(IUIAutomationElement e);
}

[StructLayout(LayoutKind.Sequential)]
struct UiaRect { public int L, T, R, B; }

// vtable: Invoke=1 (IUIAutomationInvokePattern in UIAutomationClient.h, not counting IUnknown)
[GeneratedComInterface, Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059")]
partial interface IUIAutomationInvokePattern
{
    void Invoke();                                                                // 1
}

[GeneratedComInterface, Guid("a94cd8b1-0844-4cd6-9d2d-640537ab39e9")]
partial interface IUIAutomationValuePattern
{
    void SetValue([MarshalAs(UnmanagedType.BStr)] string val);                    // 1
    [return: MarshalAs(UnmanagedType.BStr)] string get_CurrentValue();            // 2
}

// vtable: DocumentRange=5 (IUIAutomationTextPattern in UIAutomationClient.h, not counting IUnknown). For TextRange, GetText=10
[GeneratedComInterface, Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a")]
partial interface IUIAutomationTextPattern
{
    void _RangeFromPoint(); void _RangeFromChild(); void _GetSelection(); void _GetVisibleRanges();   // 1-4
    IUIAutomationTextRange get_DocumentRange();                                   // 5
}

[GeneratedComInterface, Guid("a543cc6a-f4ae-494b-8239-c814481187a8")]
partial interface IUIAutomationTextRange
{
    void _Clone(); void _Compare(); void _CompareEndpoints(); void _ExpandToEnclosingUnit(); void _FindAttribute();
    void _FindText(); void _GetAttributeValue(); void _GetBoundingRectangles(); void _GetEnclosingElement();        // 1-9
    [return: MarshalAs(UnmanagedType.BStr)] string GetText(int maxLength);        // 10
}

// Defines up to the 41st, BoundingRectangle. Numbers were counted in UIAutomationClient.h (1-based, not counting IUnknown; confirmed on real hardware).
// 14=GetCurrentPattern, 18=ProcessId, 19=ControlType, 21=Name, 24=HasKeyboardFocus, 26=IsEnabled, 27=AutomationId, 28=ClassName,
// 33=IsPassword, 34=NativeWindowHandle, 36=IsOffscreen, 41=BoundingRectangle. The rest is filler
[GeneratedComInterface, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
partial interface IUIAutomationElement
{
    void _SetFocus(); void _GetRuntimeId(); void _FindFirst(); void _FindAll(); void _FindFirstBuildCache(); void _FindAllBuildCache();
    void _BuildUpdatedCache(); void _GetCurrentPropertyValue();
    void _GetCurrentPropertyValueEx(); void _GetCachedPropertyValue(); void _GetCachedPropertyValueEx(); void _GetCurrentPatternAs();
    void _GetCachedPatternAs();
    nint GetCurrentPattern(int patternId);                                        // 14 (IUnknown*; 0 if there is no pattern)
    void _GetCachedPattern(); void _GetCachedParent(); void _GetCachedChildren();
    int get_CurrentProcessId();                                                   // 18
    int get_CurrentControlType();                                                 // 19
    void _20_LocalizedControlType();
    [return: MarshalAs(UnmanagedType.BStr)] string get_CurrentName();             // 21
    void _22(); void _23();
    int get_CurrentHasKeyboardFocus();                                            // 24
    void _25();
    int get_CurrentIsEnabled();                                                   // 26
    [return: MarshalAs(UnmanagedType.BStr)] string get_CurrentAutomationId();     // 27
    [return: MarshalAs(UnmanagedType.BStr)] string get_CurrentClassName();        // 28
    void _29(); void _30(); void _31(); void _32();
    int get_CurrentIsPassword();                                                  // 33
    nint get_CurrentNativeWindowHandle();                                         // 34
    void _35();
    int get_CurrentIsOffscreen();                                                 // 36
    void _37(); void _38(); void _39(); void _40();
    UiaRect get_CurrentBoundingRectangle();                                       // 41
}
