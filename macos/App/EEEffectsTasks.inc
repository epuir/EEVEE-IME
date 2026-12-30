namespace {
NSString *effectSummary(const Scene &scene) {
    Settings s=scene.settings;
    NSString *snow=s.kind==Snow ? (s.pile ? @"\n底部积雪　开" : @"\n底部积雪　关") : @"";
    return [NSString stringWithFormat:@"#%d　%@　%@\n\n速度　%g ×\n密度　%g ×\n风力　%g（负数向左）\n颜色　%@%@\n音乐联动　%@",
        scene.id,titleFor(s),scene.paused ? @"已暂停" : @"运行中",s.speed,s.density,s.wind,
        s.color<0 ? @"自然配色" : hex(s.color),snow,EEAudioLinked(scene.id) ? @"开" : @"关"];
}
NSDictionary *effectRow(const Scene &scene) {
    return @{@"id":[NSString stringWithFormat:@"scene-%d",scene.id],@"scene":@(scene.id),@"effect":@"scene",
        @"name":[NSString stringWithFormat:@"#%d　%@",scene.id,titleFor(scene.settings)],
        @"state":scene.paused ? @"已暂停" : @"运行中",@"toggle":scene.paused ? @"继续" : @"暂停",
        @"settings":encode(scene.settings),@"paused":@(scene.paused),@"details":effectSummary(scene)};
}
// This is the full set of changes available to the model. Screen, pointer,
// microphone, system audio and file access can never be enabled by a reply.
bool effectChange(NSDictionary *changes, Scene &scene) {
    if (![changes isKindOfClass:NSDictionary.class] || !changes.count) return false;
    Scene updated=scene;
    Settings &s=updated.settings;
    for (NSString *key in changes) {
        id value=changes[key];
        if ([key isEqual:@"color"]) {
            if (![value isKindOfClass:NSString.class]) return false;
            if ([value isEqual:@"default"]) s.color=-1;
            else if ((s.color=rgb(value))<0) return false;
        } else if ([key isEqual:@"paused"] || [key isEqual:@"pile"]) {
            if (CFGetTypeID((__bridge CFTypeRef)value)!=CFBooleanGetTypeID()) return false;
            if ([key isEqual:@"paused"]) updated.paused=[value boolValue];
            else if (s.kind==Snow) s.pile=[value boolValue];
            else return false;
        } else {
            if (![value isKindOfClass:NSNumber.class] || CFGetTypeID((__bridge CFTypeRef)value)==CFBooleanGetTypeID()) return false;
            double number=[value doubleValue];
            if (!std::isfinite(number)) return false;
            if ([key isEqual:@"speed"]) s.speed=number;
            else if ([key isEqual:@"density"]) s.density=number;
            else if ([key isEqual:@"wind"]) s.wind=number;
            else return false;
        }
    }
    if (!s.valid()) return false;
    scene=updated;
    return true;
}
bool effectTaskChecks() {
    Scene s{2,Settings()};
    NSDictionary *snapshot=effectRow(s);
    if (!EEPreviewEffectChange(snapshot,@{@"wind":@(-2),@"speed":@1.5,@"color":@"#FF6600",@"pile":@YES,@"paused":@YES}) ||
        ![snapshot isEqual:effectRow(s)]) return false;
    for (NSDictionary *bad in @[@{},@{@"speed":@5},@{@"speed":@YES},@{@"wind":@(-3.1)},@{@"pile":@1},
         @{@"speed":@0.5,@"interactive":@YES},@{@"audio":@"system"},@{@"color":@"#fff"},@{@"script":@"pwd"}]) {
        if (effectChange(bad,s) || ![snapshot isEqual:effectRow(s)]) return false;
    }
    return effectChange(@{@"speed":@0.6,@"paused":@YES},s) && s.paused && s.settings.speed==.6 &&
        ![snapshot isEqual:effectRow(s)];
}
}
NSString *EEPreviewEffectChange(NSDictionary *task, NSDictionary *changes) {
    if (![task[@"effect"] isEqual:@"scene"]) return nil;
    Settings s;
    if (!decode(task[@"settings"],s)) return nil;
    Scene next{[task[@"scene"] intValue],s};
    next.paused=[task[@"paused"] boolValue];
    return effectChange(changes,next) ? effectSummary(next) : nil;
}
