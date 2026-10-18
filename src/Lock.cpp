#include "Lock.h"
#include "Diagnostics.h"

namespace
{
    // Locks nest a few deep at most (a module's lock, then diag's or the log's). Past the cap a lock is still
    // taken and left, only not noted, so a fault there is not freed: counted once as `lock_list_full`.
    const int CAP = 16;
    __declspec(thread) CRITICAL_SECTION* t_held[CAP];
    __declspec(thread) int t_depth = 0;         // may exceed CAP: the ones past it are not in t_held
    __declspec(thread) int t_freed = 0;         // freed by releaseSince since the last reportFreed
    __declspec(thread) bool t_overflowSeen = false;
}

namespace held
{
    void enter(CRITICAL_SECTION& cs)
    {
        EnterCriticalSection(&cs);
        if (t_depth < CAP)
            t_held[t_depth] = &cs;
        else
            t_overflowSeen = true;
        ++t_depth;
    }

    void leave(CRITICAL_SECTION& cs)
    {
        // Mostly the newest; a ScopedLock left early (leave() before an inner scope ends) is not.
        int top = t_depth < CAP ? t_depth : CAP;
        if (t_depth > CAP)
            --t_depth;      // an unnoted one; which one does not matter, they are past the list
        else
        {
            for (int i = top - 1; i >= 0; --i)
            {
                if (t_held[i] != &cs)
                    continue;
                for (int j = i; j < top - 1; ++j)
                    t_held[j] = t_held[j + 1];
                --t_depth;
                break;
            }
        }
        LeaveCriticalSection(&cs);
    }

    int depth() { return t_depth; }

    int releaseSince(int mark)
    {
        int n = 0;
        while (t_depth > mark)
        {
            --t_depth;
            if (t_depth < CAP)
            {
                LeaveCriticalSection(t_held[t_depth]);
                ++n;
            }
        }
        t_freed += n;
        return n;
    }

    void reportFreed()
    {
        if (t_overflowSeen)
        {
            t_overflowSeen = false;
            diag::count("lock_list_full");
        }
        for (; t_freed > 0; --t_freed)
            diag::count("lock_freed_on_fault");
    }
}
