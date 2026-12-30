// Private to EEModel.m. Keep profile persistence behind the same test/Keychain boundary.
static NSString *const EECodexKey = @"EEModel.CodexProfile.v1";
static NSString *const EERolesKey = @"EEModel.Roles.v1";

static BOOL optionError(NSError **error, NSString *reason) {
    if (error) *error=[NSError errorWithDomain:@"EEModel" code:2 userInfo:@{NSLocalizedDescriptionKey:reason}];
    return NO;
}

static BOOL plainID(id name, NSUInteger limit) {
    return stringValue(name).length && [name length]<=limit &&
        [name rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location==NSNotFound;
}

static BOOL validOptions(NSDictionary *row);
static NSDictionary *codexProfile(void) {
    id stored=setting(EECodexKey);
    NSDictionary *saved=dictionary(stored);
    if ([saved[@"id"] isEqual:@"codex"] && [saved[@"provider"] isEqual:@"codex"] &&
        [saved[@"endpoint"] isEqual:@""] && plainID(saved[@"name"],128) &&
        ([saved[@"model"] isEqual:@""] || plainID(saved[@"model"],256)) && validOptions(saved) &&
        ([saved[@"identity"] isEqual:@"codex"] || identifierValid(stringValue(saved[@"identity"])))) return saved;
    if (stored) return @{@"id":@"codex",@"name":@"Codex（请重新保存）",@"identity":@"unavailable",
            @"provider":@"codex",@"endpoint":@"",@"model":@"",@"invalid":@YES};
    return @{@"id":@"codex",@"name":@"Codex",@"identity":@"codex",@"provider":@"codex",
             @"endpoint":@"",@"model":@"",@"images":@"auto"};
}

static NSString *providerID(NSDictionary *row) {
    if (stringValue(row[@"provider"]).length) return row[@"provider"];
    NSString *host=[NSURL URLWithString:stringValue(row[@"endpoint"])].host.lowercaseString;
    return [host isEqual:@"api.deepseek.com"] ? @"deepseek" :
           [host isEqual:@"api.openai.com"] ? @"openai" : @"compatible";
}

static NSDictionary *connection(NSString *uid) {
    if ([uid isEqual:@"codex"]) {
        NSDictionary *row=codexProfile();
        return row[@"invalid"] ? nil : row;
    }
    NSDictionary *item=profile(uid);
    if (!item || item[@"provider"]) return item;
    NSMutableDictionary *fields=item.mutableCopy;
    fields[@"provider"]=providerID(item);
    fields[@"images"]=@"auto";
    return fields.copy;
}

static NSDictionary *catalogItem(NSDictionary *row, NSString *model) {
    if ([row[@"catalog"] isKindOfClass:NSArray.class])
        for (NSDictionary *entry in row[@"catalog"])
            if ([dictionary(entry)[@"id"] isEqual:model]) return entry;
    return nil;
}

// Only model-specific settings travel across a model switch. Do not copy
// credentials, business grants, roles or the service catalog into this cache.
static NSString *optionID(NSDictionary *row) {
    NSString *model=stringValue(row[@"model"]);
    return [row[@"provider"] isEqual:@"aioa"] && [model isEqual:@"AIOA"] ? @"" : model;
}
static NSDictionary *modelOptions(NSDictionary *row, NSString *model) {
    if (!row || !model) return @{};
    if ([row[@"provider"] isEqual:@"aioa"] && [model isEqual:@"AIOA"]) model=@"";
    NSDictionary *found=nil;
    if ([optionID(row) isEqual:model]) found=row;
    else if ([row[@"modelOptions"] isKindOfClass:NSArray.class]) {
        for (id item in row[@"modelOptions"]) {
            if ([dictionary(item)[@"model"] isEqual:model]) { found=item; break; }
        }
    }
    if (!found || found[@"invalid"]) return @{};
    NSMutableDictionary *copy=[@{@"model":model} mutableCopy];
    for (NSString *key in @[@"images",@"efforts",@"instructionEffort",@"chatEffort",@"manual",@"instruction",@"chat"])
        if (found[key]) copy[key]=found[key];
    return copy.copy;
}
static void retainOptions(NSMutableDictionary *row,NSDictionary *old) {
    if (!old || old[@"invalid"] || ![old[@"endpoint"] isEqual:row[@"endpoint"]] ||
        ![providerID(old) isEqual:providerID(row)]) return;
    NSMutableArray *others=[NSMutableArray array];
    NSString *current=optionID(row), *prior=optionID(old);
    if (![prior isEqual:current]) [others addObject:modelOptions(old,prior)];
    for (NSDictionary *entry in old[@"modelOptions"]) {
        NSString *model=entry[@"model"];
        if (![model isEqual:current] && ![model isEqual:prior]) [others addObject:entry];
        if (others.count>=128) break;
    }
    if (others.count) row[@"modelOptions"]=others.copy;
}

static BOOL legacyPair(NSDictionary *row) {
    NSString *model=row[@"model"];
    if (![providerID(row) isEqual:@"deepseek"]) return NO;
    for (NSString *target in @[model ?: @"",@"deepseek-flash",@"deepseek-v4-pro"]) {
        NSDictionary *entry=catalogItem(row,target), *saved=modelOptions(row,target);
        if (entry[@"efforts"] || entry[@"images"] || saved[@"efforts"] ||
            (saved[@"images"] && ![saved[@"images"] isEqual:@"auto"])) return NO;
    }
    return [row[@"images"] isEqual:@"auto"] &&
        [@[@"https://api.deepseek.com/chat/completions",@"https://api.deepseek.com/v1/chat/completions"]
            containsObject:row[@"endpoint"]] &&
        [@[@"deepseek-flash",@"deepseek-v4-flash",@"deepseek-v4-pro"] containsObject:model];
}

static NSArray *effortsFor(NSDictionary *row, NSString *model) {
    id manual=modelOptions(row,model)[@"efforts"];
    NSArray *levels=[EEProvider validatedEfforts:manual ?: catalogItem(row,model)[@"efforts"]];
    if (!levels && [providerID(row) isEqual:@"deepseek"] && [model isEqual:@"deepseek-v4-pro"] &&
        !legacyPair(row)) return @[@"low",@"high",@"max"];
    return levels;
}

static BOOL textOnly(NSDictionary *row, NSString *model) {
    NSString *images=modelOptions(row,model)[@"images"];
    if ([images isEqual:@"yes"]) return NO;
    if ([images isEqual:@"no"]) return YES;
    NSNumber *flag=catalogItem(row,model)[@"images"];
    if ([flag isKindOfClass:NSNumber.class]) return !flag.boolValue;
    return [providerID(row) isEqual:@"deepseek"] && [model isEqual:@"deepseek-v4-pro"];
}

static BOOL validService(NSString *provider, NSString *endpoint) {
    if ([provider isEqual:@"codex"]) return !endpoint.length;
    if (![EEProvider requestURL:@{@"provider":provider ?: @"",@"endpoint":endpoint ?: @""}]) return NO;
    if ([provider isEqual:@"aioa"]) return [endpoint hasSuffix:@"/v1/responses"];
    return [@[@"compatible",@"openai",@"deepseek"] containsObject:provider];
}

// Whitelist public metadata, never copy UI dictionaries or arbitrary server JSON to preferences.
static NSDictionary *publicOptions(NSDictionary *fields, NSError **error) {
    NSMutableDictionary *result=[NSMutableDictionary dictionary];
    NSString *provider=providerID(fields);
    NSString *images=fields[@"images"] ?: @"auto";
    if (![@[@"auto",@"yes",@"no"] containsObject:images]) return nil;
    result[@"provider"]=provider;
    result[@"images"]=images;
    if ([provider isEqual:@"aioa"]) {
        for (NSString *key in @[@"aioaStreaming",@"aioaShowSummary"]) {
            if (fields[key] && ![fields[key] isKindOfClass:[@YES class]]) return nil;
        }
        result[@"aioaStreaming"]=fields[@"aioaStreaming"] ?: @YES;
        result[@"aioaShowSummary"]=fields[@"aioaShowSummary"] ?: @NO;
    }
    if (fields[@"efforts"]) {
        result[@"efforts"]=[EEProvider validatedEfforts:fields[@"efforts"]];
        if (!result[@"efforts"]) { optionError(error,@"思考档位无效，请检查重复或空白的参数。"); return nil; }
    }
    NSArray *catalog=fields[@"catalog"] ?: @[];
    if (![catalog isKindOfClass:NSArray.class] || catalog.count>4096) return nil;
    NSMutableArray *entries=[NSMutableArray array];
    NSMutableSet *seen=[NSMutableSet set];
    for (NSDictionary *item in catalog) {
        if (![item isKindOfClass:NSDictionary.class] || !plainID(item[@"id"],512) ||
            [seen containsObject:item[@"id"]]) return nil;
        [seen addObject:item[@"id"]];
        NSMutableDictionary *entry=[@{@"id":item[@"id"],@"name":plainID(item[@"name"],512)?item[@"name"]:item[@"id"]} mutableCopy];
        if ([item[@"images"] isKindOfClass:NSNumber.class]) entry[@"images"]=@([item[@"images"] boolValue]);
        if (item[@"efforts"]) {
            entry[@"efforts"]=[EEProvider validatedEfforts:item[@"efforts"]];
            if (!entry[@"efforts"]) return nil;
        }
        if (plainID(item[@"suggestedEffort"],64)) entry[@"suggestedEffort"]=item[@"suggestedEffort"];
        [entries addObject:entry.copy];
    }
    result[@"catalog"]=entries.copy;
    for (NSString *key in @[@"instructionEffort",@"chatEffort"]) {
        NSString *value=stringValue(fields[key]);
        if (value.length && ![EEProvider validatedEfforts:@[value]]) return nil;
        result[key]=value;
    }
    if ([provider isEqual:@"aioa"] && [fields[@"businessConsent"] isEqual:@YES]) {
        NSArray *tools=fields[@"connectors"] ?: @[];
        if (![tools isKindOfClass:NSArray.class] || tools.count>128) return nil;
        for (id tool in tools) if (!plainID(tool,512)) return nil;
        NSString *expert=stringValue(fields[@"expert"]);
        if (expert.length && !plainID(expert,512)) return nil;
        if (expert.length || tools.count) {
            result[@"businessConsent"]=@YES;
            result[@"connectors"]=tools.copy;
            result[@"expert"]=expert;
        }
    }
    return result.copy;
}

static BOOL validChoices(NSDictionary *row) {
    if (row[@"images"] && ![@[@"auto",@"yes",@"no"] containsObject:row[@"images"]]) return NO;
    if (row[@"efforts"] && ![EEProvider validatedEfforts:row[@"efforts"]]) return NO;
    for (NSString *key in @[@"instructionEffort",@"chatEffort"])
        if (row[key] && ![row[key] isKindOfClass:NSString.class]) return NO;
    for (NSString *key in @[@"instruction",@"chat",@"manual"])
        if (row[key] && ![row[key] isKindOfClass:NSNumber.class]) return NO;
    return YES;
}
static BOOL validOptions(NSDictionary *row) {
    if (!validChoices(row)) return NO;
    for (NSString *key in @[@"aioaStreaming",@"aioaShowSummary"])
        if (row[key] && ![row[key] isKindOfClass:[@YES class]]) return NO;
    for (NSString *key in @[@"catalog",@"modelOptions",@"connectors"])
        if (row[key] && ![row[key] isKindOfClass:NSArray.class]) return NO;
    if ([row[@"catalog"] count]>4096 || [row[@"modelOptions"] count]>128 ||
        (row[@"expert"] && ![row[@"expert"] isKindOfClass:NSString.class])) return NO;
    for (id tool in row[@"connectors"]) if (!plainID(tool,512)) return NO;
    for (id item in row[@"catalog"]) {
        if (!plainID(dictionary(item)[@"id"],512) ||
            (item[@"name"] && !plainID(item[@"name"],512)) ||
            (item[@"images"] && ![item[@"images"] isKindOfClass:NSNumber.class]) ||
            (item[@"efforts"] && ![EEProvider validatedEfforts:item[@"efforts"]])) return NO;
    }
    for (id item in row[@"modelOptions"])
        if (![dictionary(item)[@"model"] isKindOfClass:NSString.class] || !validChoices(item)) return NO;
    return YES;
}

static NSDictionary *activeRoles(void) {
    NSDictionary *bindings=dictionary(setting(EERolesKey));
    NSString *owner=EEModel.profileIdentity;
    if ([owner isEqual:@"unavailable"]) return @{};
    NSDictionary *roles=dictionary(bindings[owner]);
    NSMutableDictionary *result=[NSMutableDictionary dictionary];
    for (NSString *key in @[@"vision",@"review",@"team"]) {
        if ([key isEqual:@"vision"] && [roles[@"primaryVisionOnly"] isEqual:@YES]) continue;
        if (!roles[key]) continue;
        NSDictionary *role=dictionary(roles[key]);
        result[key]=plainID(role[@"id"],64) && plainID(role[@"model"],512) &&
            (!role[@"effort"] || [role[@"effort"] isKindOfClass:NSString.class]) ? role : @{@"stale":@YES};
    }
    return result.copy;
}

static NSString *boundModel(NSDictionary *row,NSDictionary *role) {
    return stringValue(role[@"model"]).length ? role[@"model"] : row[@"model"];
}

static NSDictionary *authorizedConnection(NSDictionary *role, BOOL vision) {
    if (![role[@"consent"] isEqual:@YES] || !plainID(role[@"model"],512)) return nil;
    NSDictionary *row=connection(role[@"id"]);
    if (!row || ![role[@"identity"] isEqual:row[@"identity"]]) return nil;
    NSString *model=boundModel(row,role);
    if (([row[@"provider"] isEqual:@"aioa"] && [model isEqual:@"AIOA"]) || (vision && textOnly(row,model))) return nil;
    NSArray *levels=effortsFor(row,model);
    if ([role[@"effort"] length] && levels && ![levels containsObject:role[@"effort"]]) return nil;
    return row;
}

static void forgetOwner(NSString *owner) {
    if (!owner.length) return;
    NSMutableDictionary *all=dictionary(setting(EERolesKey)).mutableCopy;
    [all removeObjectForKey:owner];
    put(EERolesKey,all.copy);
}

static NSString *profileToken(NSDictionary *row) {
    if ([row[@"identity"] isEqual:@"codex"]) return @"codex";
    return row ? [NSString stringWithFormat:@"%@:%@",row[@"id"],row[@"identity"]] : @"unavailable";
}

// The CLI can change accounts while the input method is running. Persist only
// a comparison token, never the user's email, auth token or account response.
static BOOL checkCodexLogin(NSDictionary *response, BOOL *identified) {
    NSDictionary *account=dictionary(response[@"account"]);
    NSString *name=stringValue(account[@"accountId"]);
    if (!name.length) name=stringValue(account[@"email"]);
    if (!name.length) name=stringValue(account[@"id"]);
    NSString *user=stringValue(response[@"userId"]);
    *identified=name.length || user.length;
    if (!*identified) return YES; // Older CLIs can still be used without sharing.
    NSData *data=encode(@[name,user,stringValue(dictionary(response[@"workspaceRouting"])[@"chatgptAccountId"])]);
    unsigned char bytes[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256(data.bytes,(CC_LONG)data.length,bytes);
    NSString *fingerprint=[[NSData dataWithBytes:bytes length:sizeof(bytes)] base64EncodedStringWithOptions:0];
    __block BOOL ok=YES;
    dispatch_sync(dispatch_get_main_queue(),^{
        NSString *key=@"EEModel.CodexLogin";
        NSString *old=stringValue(setting(key));
        if ([old isEqual:fingerprint]) return;
        put(key,fingerprint);
        if (!old.length) return;
        ok=NO;
        NSMutableDictionary *row=codexProfile().mutableCopy;
        if (row[@"invalid"]) return;
        forgetOwner(profileToken(row));
        row[@"identity"]=NSUUID.UUID.UUIDString;
        [row removeObjectForKey:@"catalog"];
        [row removeObjectForKey:@"modelOptions"];
        put(EECodexKey,row.copy);
        changed();
    });
    return ok;
}
