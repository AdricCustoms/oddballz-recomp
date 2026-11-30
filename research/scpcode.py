"""Operand-aware view of SCP scripts, using the game's own opcode table (names + argument types).
Argument types: a = action, b = ball, c = cue, d = sound, f = fudger (40 + prop group), o = sprite/object,
s = frame number, # = number, w = ?. Any argument may instead be 'rand a b' (30028 a b)."""
OPS = {
 0: ('startPos', ''), 1: ('actionDone', ''), 2: ('actionStart', 'a'), 3: ('alignScripts', ''), 4: ('alignBallToPtSetup', 'b##'),
 5: ('alignBallToPtGo', ''), 6: ('alignBallToPtStop', ''), 7: ('alignFudgeBallToPtSetup', 'f#'), 8: ('cueCode', 'c'), 9: ('debugCode', '#'),
 10: ('disableFudgeAim', 'f'), 11: ('disableSwing', ''), 12: ('enableFudgeAim', 'f'), 13: ('enableSwing', 'o'), 14: ('endLoop', ''),
 15: ('endLoopAlign', ''), 16: ('glueScripts', ''), 17: ('glueScriptsBall', 'b'), 18: ('interruptionsDisable', ''), 19: ('interruptionsEnable', ''),
 20: ('lookAtLocation', '##'), 21: ('lookAtRandomPt', ''), 22: ('lookAtSprite', 'o'), 23: ('lookAtUser', ''), 24: ('lookFoward', ''),
 25: ('playAction', 'a#'), 26: ('playLayeredAction', 'a##'), 27: ('playTransitionToAction', 'a'), 28: ('rand', '##'), 29: ('resetFudger', 'f'),
 30: ('resumeFudging', 'f'), 31: ('sequence', 'ss'), 32: ('sequenceToEnd', 's'), 33: ('sequenceToStart', 's'), 34: ('setFudgeAimDefaults', 'f####'),
 35: ('setFudgerDrift', 'f#'), 36: ('setFudgerRate', 'f#'), 37: ('setFudgerTarget', 'f#'), 38: ('setFudgerNow', 'f#'), 39: ('setHeadTrackAcuteness', '#'),
 40: ('setHeadTrackMode', '#'), 41: ('setReverseHeadTrack', '#'), 42: ('soundEmptyQueue', ''), 43: ('soundLoop', '#'), 44: ('soundSetPan', '#'),
 45: ('soundPlay', 'd'), 46: ('soundPlay', 'dd'), 47: ('soundPlay', 'ddd'), 48: ('soundPlay', 'dddd'), 49: ('soundPlay', 'ddddd'),
 50: ('soundQueue', 'd'), 51: ('soundQueue', 'dd'), 52: ('soundQueue', 'ddd'), 53: ('soundQueue', 'dddd'), 54: ('soundQueue', 'ddddd'),
 55: ('soundSetDefltVocPitch', '#'), 56: ('soundSetPitch', '#'), 57: ('soundSetVolume', '#'), 58: ('soundStop', ''), 59: ('startLoop', '#'),
 60: ('stopFudging', 'f'), 61: ('suspendFudging', 'f'), 62: ('targetSprite', 'o###'), 63: ('throwMe', ''), 64: ('endPos', ''),
}

def parse(script):
    """script = tuple of words (starting 30000 ... 30064). Returns a list of (kind, value, position) for every
    word: kind is 'op', 'rand', or the argument type letter; position lets callers rewrite in place.
    Bare numbers between instructions are frame numbers (the game shows a single frame)."""
    out = []; k = 0; n = len(script)
    while k < n:
        w = script[k]
        if 30000 <= w <= 30064:
            name, args = OPS[w - 30000]; out.append(('op', name, k)); k += 1
            for t in args:
                if k < n and script[k] == 30028:
                    out.append(('rand', None, k)); out.append((t, script[k + 1], k + 1)); out.append((t, script[k + 2], k + 2)); k += 3
                else:
                    if k < n: out.append((t, script[k], k))
                    k += 1
        else:
            out.append(('s', w, k)); k += 1      # a single frame
    return out
