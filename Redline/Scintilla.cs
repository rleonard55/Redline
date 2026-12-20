namespace Redline;

// Only the focused direct Scintilla child of Notepad++ is supported. Messages carry
// scalar values only. Never pass cross-process buffers or retrieve a document.
sealed record Scintilla(nint Window, nint Editor, nint Buffer, int Start, int Line)
{
    const uint CurrentBuffer = 1024 + 1000 + 60; // NPPM_GETCURRENTBUFFERID
    const uint CharAt=2007, Position=2008, Anchor=2009, LineEnd=2136, CodePage=2137, ReadOnly=2140,
        SetSelection=2160, XAt=2164, YAt=2165, LineOf=2166, LineStart=2167, TextHeight=2279,
        Focus=2381, SelectionMode=2423, Selections=2570;
    static readonly UTF8Encoding Utf8 = new(false,true);
    [DllImport("user32")] static extern nint GetParent(nint hwnd);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint hwnd,out int pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(nint hwnd,StringBuilder name,int length);
    [DllImport("user32")] static extern bool ClientToScreen(nint hwnd,ref System.Drawing.Point pt);
    [DllImport("user32")] static extern nint SendMessageTimeoutW(nint hwnd,uint message,nint w,nint l,uint flags,uint timeout,out nint result);

    static bool Class(nint hwnd,string name)
    {
        var value=new StringBuilder(64);
        return GetClassName(hwnd,value,value.Capacity)>0 && value.ToString()==name;
    }
    static nint Query(nint hwnd,uint message,int w=0,int l=0)
    {
        if (SendMessageTimeoutW(hwnd,message,w,l,2,80,out var answer)==0) throw new TimeoutException();
        return answer;
    }
    static int Get(nint hwnd,uint message,int w=0,int l=0) => checked((int)Query(hwnd,message,w,l));

    public static (Snapshot,Scintilla)? Capture(nint window,nint edit,int pid,string app,CancellationToken ct)
    {
        if (!app.Equals("notepad++.exe",StringComparison.OrdinalIgnoreCase) || edit==0 ||
            Surface.GetForegroundWindow()!=window || GetParent(edit)!=window ||
            GetWindowThreadProcessId(edit,out int owner)==0 || owner!=pid ||
            !Class(window,"Notepad++") || !Class(edit,"Scintilla") ||
            Get(edit,Focus)!=1 || Get(edit,ReadOnly)!=0 || Get(edit,CodePage)!=65001 ||
            Get(edit,Selections)!=1 || Get(edit,SelectionMode)!=0) return null;
        var buffer=Query(window,CurrentBuffer);
        if (buffer==0) return null;
        int pos=Get(edit,Position), anchor=Get(edit,Anchor);
        if(pos<0 || anchor<0)return null;
        int line=Get(edit,LineOf,pos), first=Get(edit,LineStart,line), last=Get(edit,LineEnd,line);
        if(line<0 || first<0 || last<first || Math.Min(anchor,pos)<first || Math.Max(anchor,pos)>last) return null;
        var native=new Scintilla(window,edit,buffer,first,line);
        int start=first, end=last;
        bool partial=last-first>Snapshot.Limit;
        if(partial)
        {
            start=Math.Clamp(pos-1700,first,last-Snapshot.Limit);
            end=start+Snapshot.Limit;
            if(anchor<start || anchor>end)return null;
        }
        byte[] data=new byte[end-start];
        var timer=Stopwatch.StartNew();
        for(int i=0;i<data.Length;i++)
        {
            if(i%16==0)
            {
                ct.ThrowIfCancellationRequested();
                if(timer.ElapsedMilliseconds>400 || !native.Active())return null;
            }
            data[i]=(byte)Get(edit,CharAt,start+i);
        }
        if(!native.Active() || Get(edit,Position)!=pos || Get(edit,Anchor)!=anchor || Get(edit,LineEnd,line)!=last)return null;
        if(partial)
        {
            while(start<end && (data[0]&0xc0)==0x80){data=data[1..];start++;}
            while(end<last && end>start && (Get(edit,CharAt,end)&0xc0)==0x80)end--;
        }
        if(Math.Min(pos,anchor)<start || Math.Max(pos,anchor)>end)return null;
        try
        {
            string text=Utf8.GetString(data,0,end-start);
            if(text.IndexOfAny(['\r','\n','\0'])>=0)return null;
            int caret=Utf8.GetCharCount(data,0,Math.Min(anchor,pos)-start);
            int selected=Utf8.GetCharCount(data,Math.Min(anchor,pos)-start,Math.Abs(pos-anchor));
            var snap=new Snapshot($"{pid}/{edit}/{buffer}/{line}/{start}",window,app,text,caret,selected,partial);
            return (snap,native with {Start=start});
        }
        catch(DecoderFallbackException){return null;}
    }

    public bool Active() => Surface.GetForegroundWindow()==Window && GetParent(Editor)==Window &&
        Get(Editor,Focus)==1 && Query(Window,CurrentBuffer)==Buffer && Get(Editor,ReadOnly)==0;
    internal static int Offset(string text,int index) => Utf8.GetByteCount(text.AsSpan(0,index));
    public bool Select(string text,int at,int count)
    {
        int left=Start+Offset(text,at), right=Start+Offset(text,at+count);
        if(!Active())return false;
        Query(Editor,SetSelection,left,right);
        return Active() && Get(Editor,Anchor)==left && Get(Editor,Position)==right;
    }
    public Rect Extent(string text)
    {
        var origin=new System.Drawing.Point();
        if(!ClientToScreen(Editor,ref origin) || !Active())return Rect.Empty;
        int end=Start+Offset(text,text.Length);
        int height=Get(Editor,TextHeight,Line);
        // SCI_GETXOFFSET accounts for horizontal scrolling. The first character's
        // client x already includes the line number and folding columns.
        int left=Get(Editor,XAt,0,Start)+Get(Editor,2398);
        int top=Get(Editor,YAt,0,Start),bottom=Get(Editor,YAt,0,end)+height;
        return height>0 && bottom>top && Active()?new Rect(origin.X+left,origin.Y+top,1,bottom-top):Rect.Empty;
    }

    public List<Mark> Layout(Snapshot snap,Finding[] items,Rect bounds,CancellationToken ct)
    {
        var result=new List<Mark>();
        var origin=new System.Drawing.Point();
        int height=Get(Editor,TextHeight,Line);
        if(height<=0 || !ClientToScreen(Editor,ref origin))return result;
        foreach(var f in items.Take(40))
        {
            ct.ThrowIfCancellationRequested();
            int from=Start+Offset(snap.Text,f.Start), to=Start+Offset(snap.Text,f.End);
            int y=Get(Editor,YAt,0,from), left=Get(Editor,XAt,0,from), right=Get(Editor,XAt,0,to);
            if(y!=Get(Editor,YAt,0,to) || right<=left) continue;
            var visible=Rect.Intersect(bounds,new Rect(origin.X+left,origin.Y+y,right-left,height));
            if(!visible.IsEmpty && visible.Width>0 && visible.Height>0)result.Add(new(visible,f));
        }
        return Active()?result:[];
    }
}

