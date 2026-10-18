// A critical section held for a stretch of a scope, and the locks a thread holds right now.
//
// leave() ends the hold early and enter() takes it again; whatever is still held when the scope ends is left by
// the destructor, so an exception between the two (an allocation, an Ogre call) can never leave the lock taken
// and block every later caller for good.
//
// A fault caught by an __except is not covered by that: under /EHsc the frames between the fault and the handler
// are left without their destructors. So every lock of ours (ScopedLock and each file's own `Lock`) also goes
// through held::enter / held::leave, which keep a short per-thread list of what is held, and each __except that
// runs our own code (Stance's guarded, Api's call*) notes held::depth() before its __try and calls
// held::releaseSince on a fault: the locks taken inside the guarded call are left, the ones its caller holds stay.
// The data such a lock guarded may be half-written; that is still better than every later caller blocking.
// The guards around raw reads of game memory (Visual's guardedRead, Hooks' hopOnce) take no lock and skip this.
// kit/log.h keeps its own bare lock: it holds it over a few ring-index moves, never a read of the game.
// /EHa would run the destructors instead, but it also lets every catch (...) swallow access violations and
// stack overflows, so the project stays on /EHsc.
#pragma once

#include "kit/input.h"   // Windows.h with NOMINMAX first

namespace held
{
    void enter(CRITICAL_SECTION& cs);       // EnterCriticalSection, then noted for this thread
    void leave(CRITICAL_SECTION& cs);       // the note dropped, then LeaveCriticalSection
    int depth();                            // how many this thread holds (a mark for releaseSince)
    // Leaves every lock this thread took after `mark`, newest first. Only from an __except. Returns how many.
    int releaseSince(int mark);
    // Once a guard returned false, outside the __except: counts `lock_freed_on_fault` if releaseSince freed any.
    void reportFreed();
}

class ScopedLock
{
public:
    explicit ScopedLock(CRITICAL_SECTION& cs) : cs_(cs), held_(true) { held::enter(cs_); }
    ~ScopedLock() { leave(); }
    void leave()
    {
        if (held_)
        {
            held_ = false;
            held::leave(cs_);
        }
    }
    void enter()
    {
        if (!held_)
        {
            held::enter(cs_);
            held_ = true;
        }
    }
private:
    CRITICAL_SECTION& cs_;
    bool held_;
    ScopedLock(const ScopedLock&);
    ScopedLock& operator=(const ScopedLock&);
};
