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

static NSDictionary *codexProfile(void) {
    NSDictionary *saved=dictionary(setting(EECodexKey));
    if ([saved[@"id"] isEqual:@"codex"] && [saved[@"provider"] isEqual:@"codex"] &&
        [saved[@"endpoint"] isEqual:@""] && ([saved[@"identity"] isEqual:@"codex"] ||
        identifierValid(stringValue(saved[@"identity"])))) return saved;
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
    if ([uid isEqual:@"codex"]) return codexProfile();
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

static BOOL legacyPair(NSDictionary *row) {
    NSString *model=row[@"model"];
    NSDictionary *entry=catalogItem(row,model);
    return [providerID(row) isEqual:@"deepseek"] && [row[@"images"] isEqual:@"auto"] &&
        !row[@"efforts"] && !entry[@"efforts"] && !entry[@"images"] &&
        [@[@"https://api.deepseek.com/chat/completions",@"https://api.deepseek.com/v1/chat/completions"]
            containsObject:row[@"endpoint"]] &&
        [@[@"deepseek-flash",@"deepseek-v4-flash",@"deepseek-v4-pro"] containsObject:model];
}

static NSArray *effortsFor(NSDictionary *row, NSString *model) {
    id manual=[model isEqual:row[@"model"]] ? row[@"efforts"] : nil;
    NSArray *levels=[EEProvider validatedEfforts:manual ?: catalogItem(row,model)[@"efforts"]];
    if (!levels && [providerID(row) isEqual:@"deepseek"] && [model isEqual:@"deepseek-v4-pro"] &&
        !legacyPair(row)) return @[@"low",@"high",@"max"];
    return levels;
}

static BOOL textOnly(NSDictionary *row, NSString *model) {
    if ([model isEqual:row[@"model"]]) {
        if ([row[@"images"] isEqual:@"yes"]) return NO;
        if ([row[@"images"] isEqual:@"no"]) return YES;
    }
    NSNumber *flag=catalogItem(row,model)[@"images"];
    if ([flag isKindOfClass:NSNumber.class]) return !flag.boolValue;
    return [providerID(row) isEqual:@"deepseek"] && [model isEqual:@"deepseek-v4-pro"];
}

static BOOL validService(NSString *provider, NSString *endpoint) {
    if ([provider isEqual:@"codex"]) return !endpoint.length;
    if (endpoint.length>4096 || !apiURL(endpoint)) return NO;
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

static NSDictionary *activeRoles(void) {
    NSDictionary *bindings=dictionary(setting(EERolesKey));
    return dictionary(bindings[EEModel.profileIdentity]);
}

static NSString *boundModel(NSDictionary *row,NSDictionary *role) {
    return stringValue(role[@"model"]).length ? role[@"model"] : row[@"model"];
}

static NSDictionary *authorizedConnection(NSDictionary *role, BOOL vision) {
    if (![role[@"consent"] isEqual:@YES]) return nil;
    NSDictionary *row=connection(role[@"id"]);
    if (!row || ![role[@"identity"] isEqual:row[@"identity"]]) return nil;
    NSString *model=boundModel(row,role);
    if (vision && textOnly(row,model)) return nil;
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
        forgetOwner(profileToken(row));
        row[@"identity"]=NSUUID.UUID.UUIDString;
        [row removeObjectForKey:@"catalog"];
        put(EECodexKey,row.copy);
        changed();
    });
    return ok;
}
