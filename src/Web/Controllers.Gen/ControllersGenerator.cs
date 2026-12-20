namespace Controllers.Gen;

[Generator(LanguageNames.CSharp)]
public sealed class ControllersGenerator : IIncrementalGenerator
{
    /// <summary>
    /// The pipeline, and the reason it is shaped this way (task T5.6, audit F-54).
    /// <para>
    /// An incremental generator is only incremental when every step's value is
    /// <em>comparable</em>: the driver caches a step exactly when the value it produced is
    /// equal to the one from the previous run. The model used to hold
    /// <see cref="ISymbol"/> instances — <c>MethodModel.Symbol</c> — which have no value
    /// equality, so every run produced a "different" model and everything below it re-ran,
    /// including the three emitters and their several hundred lines of generated text, on every
    /// keystroke in any file of the project.
    /// </para>
    /// <para>
    /// One thing worth stating, because it is measured rather than assumed: the syntax
    /// transform is <em>not</em> cached — <c>GetClassModel</c> runs once per candidate class
    /// declaration on every pass, even when the compilation passed in is the identical
    /// instance. What value equality buys is everything <em>downstream</em>: the model compares
    /// equal, so the <c>Collect</c>/<c>Combine</c> nodes are cached and the source output is
    /// never entered, i.e. no text is regenerated.
    /// </para>
    /// <para>
    /// Two providers feed the single source output, and each carries value-only data:
    /// <c>controllerClasses</c> (a <see cref="ControllerModel"/> per controller: strings, bools
    /// and <see cref="EquatableArray{T}"/>) and <c>compilationState</c> (the project-level facts,
    /// reduced from the <see cref="Compilation"/> the moment they are read). No symbol, syntax
    /// node or compilation instance is stored in the cached part of the pipeline.
    /// </para>
    /// </summary>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var controllerClasses = context
            .SyntaxProvider.CreateSyntaxProvider(
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, ct) => GetClassModel(ctx, ct)
            )
            .Where(static m => m is not null)
            .Select(static (m, _) => m!)
            // Named so the cache test can assert on this step's run reasons by name instead of
            // guessing at the names the driver synthesizes.
            .WithTrackingName("Controllers");

        // The project-level questions, asked as values. `hasEndpointRegistrar` has to be
        // answered even when nothing was discovered (a project with no controllers still emits
        // the `RegisterAll(object)` shim, unless an imported registrar already exists), which is
        // why it is a second provider rather than a field of some model.
        var compilationState = context
            .CompilationProvider.Select(
                static (compilation, _) =>
                    new CompilationState(
                        canHostEndpoints: CanHostEndpoints(compilation),
                        // A compilation that already has an EndpointRegistrar (typically an Exe
                        // referencing another app's generated public registrar) must not emit
                        // an empty shim: CS0436 would bind calls to the local empty
                        // implementation and the referenced app's controllers would silently
                        // never register. Projects that own controllers still emit their own
                        // registrar — an imported one cannot know about this assembly's
                        // endpoints.
                        hasEndpointRegistrar: compilation.GetTypeByMetadataName("EndpointRegistrar")
                            is not null
                    )
            )
            .WithTrackingName("CompilationState");

        context.RegisterSourceOutput(
            controllerClasses.Collect().Combine(compilationState),
            static (spc, pair) =>
            {
                var (models, state) = pair;

                // The policy is applied here, on the collected value, and not baked into the
                // models — so what the transform saw and what the emitter is allowed to emit
                // cannot drift apart.
                var controllers = state.CanHostEndpoints
                    ? models
                    : ImmutableArray<ControllerModel>.Empty;

                // Diagnostics are reported before any early return: a skipped controller's
                // diagnostic is the *reason* it produced no endpoint, so dropping it on the
                // "nothing emittable" path would silence exactly the case worth reporting. A
                // reported diagnostic declares no type, so it cannot shadow the imported
                // registrar that the early return below exists to protect.
                ReportDiagnostics(spc, controllers);

                // "No controllers" and "no controller that could be emitted" are the same
                // situation for the registrar: emitting one here would make the imported
                // registrar unreachable (CS0436 binds calls to the local, empty
                // implementation).
                if (
                    state.HasEndpointRegistrar && !controllers.Any(static c => c.SkipReason is null)
                )
                    return;

                GenerateSources(spc, controllers);
            }
        );
    }

    /// <summary>
    /// Whether this project can host generated endpoints at all: only an executable that
    /// references <c>PicoNode.Web</c>. A library would export a public
    /// <c>EndpointRegistrar</c> and collide with the app that owns the controllers.
    /// <para>
    /// Deliberately called from two places, for two different reasons, and always the same
    /// answer because it is the same method: <see cref="GetClassModel"/> asks it as a cheap
    /// pre-filter, so a library pays two dictionary lookups per class declaration and no symbol
    /// work — the cost profile it had before T5.6 — and the source output asks it as the filter
    /// that decides what may be emitted. The transform's answer cannot go stale between runs:
    /// the transform is re-evaluated on every pass (see the class remarks), so it always reads
    /// the current compilation.
    /// </para>
    /// </summary>
    private static bool CanHostEndpoints(Compilation compilation) =>
        compilation.Options.OutputKind
            is OutputKind.ConsoleApplication
                or OutputKind.WindowsApplication
        && compilation.GetTypeByMetadataName("PicoNode.Web.WebApp") is not null;

    private static ControllerModel? GetClassModel(GeneratorSyntaxContext ctx, CancellationToken ct)
    {
        // The cheap bail the pre-T5.6 transform also had, kept for the same reason: a project
        // that cannot host endpoints has nothing to describe, and this test costs two dictionary
        // lookups instead of binding a symbol for every class declaration in the project.
        if (!CanHostEndpoints(ctx.SemanticModel.Compilation))
            return null;

        var classDecl = (ClassDeclarationSyntax)ctx.Node;
        var filePath = classDecl.SyntaxTree.FilePath;

        // Match Controllers/ folder as a directory segment
        var normalized = filePath.Replace('\\', '/');
        var inControllersFolder =
            normalized.IndexOf("/Controllers/", StringComparison.Ordinal) >= 0
            || normalized.StartsWith("Controllers/", StringComparison.Ordinal);

        var semanticModel = ctx.SemanticModel;
        var classSymbol = semanticModel.GetDeclaredSymbol(classDecl, ct) as INamedTypeSymbol;
        if (classSymbol is null)
            return null;

        // Also accept classes decorated with [ApiController] (or custom [ApiControllerAttribute])
        // regardless of their folder location
        var hasApiControllerAttr = classSymbol
            .GetAttributes()
            .Any(a => a.AttributeClass?.Name == "ApiControllerAttribute");

        if (!inControllersFolder && !hasApiControllerAttr)
            return null;

        var methods = new List<MethodModel>();
        var diagnostics = new List<DiagnosticModel>();
        foreach (var member in classDecl.Members.OfType<MethodDeclarationSyntax>())
        {
            ct.ThrowIfCancellationRequested();

            var methodSymbol = semanticModel.GetDeclaredSymbol(member, ct) as IMethodSymbol;
            if (methodSymbol is null || methodSymbol.MethodKind != MethodKind.Ordinary)
                continue;

            var httpMethod = GetHttpMethod(member, methodSymbol);
            if (httpMethod is null)
                continue;

            var route = GetRoute(methodSymbol);

            methods.Add(DescribeMethod(httpMethod, route, methodSymbol));

            // PCW003: the emitter serialises an action's non-IWebResult return value, so a DTO
            // without [PicoJsonSerializable] has no generated serializer behind that call.
            var unmarkedDto = UnmarkedSerializedType(methodSymbol);
            if (unmarkedDto is not null)
            {
                var described = DiagnosticModel.Create(
                    Diagnostics.DtoNotSerializable,
                    IdentifierLocation(unmarkedDto),
                    unmarkedDto.ToDisplayString()
                );
                if (described is not null)
                    diagnostics.Add(described);
            }
        }

        var controllerName = classSymbol.Name;
        var controllerFullName = classSymbol.ToDisplayString(
            SymbolDisplayFormat.FullyQualifiedFormat
        );

        // A generic controller has no type argument to bind. The endpoint map used to spell
        // the type verbatim — `global::Ns.ItemsController<T>` — so every `T` was an unbound
        // type parameter and the whole project failed with CS0246 (audit F-53). Skip it, and
        // report it (PCW002): a controller the user wrote and this generator cannot map is a
        // build-time fact, and T5.5's comments-only note in `SkippedControllers.g.cs` is
        // superseded by the diagnostic — a comment in a generated file is invisible unless you
        // go looking for it, while an error at the controller's identifier is not.
        // `Arity > 0` is this type's own type parameters; `IsGenericType` additionally covers
        // an enclosing generic type (`Outer<T>.InnerController` has arity 0 and is just as
        // unrepresentable), so both are checked.
        if (classSymbol.Arity > 0 || classSymbol.IsGenericType)
        {
            return ControllerModel.Skipped(
                controllerName,
                controllerFullName,
                "generic controller: its type parameters cannot be bound in the generated "
                    + "endpoint map",
                DiagnosticModel.Create(
                    Diagnostics.UnsupportedController,
                    IdentifierLocation(classSymbol),
                    controllerFullName
                )
            );
        }

        // Discovered, and nothing to map. This used to `return null`, which is
        // indistinguishable from "this class is not a controller": the route 404s at run time
        // and the build says nothing. It is now PCW001, at the class identifier.
        //
        // Reported only for a class that says it is a controller, and that is measured rather
        // than assumed: the folder convention discovers *every* class declared in a
        // Controllers/ folder, DTOs and attribute stubs included (samples/PicoWeb.Samples
        // declares both beside its controllers), and a warning per DTO buries the one warning
        // that matters. A `FooDto` in that folder is not a controller that failed to map.
        if (methods.Count == 0)
        {
            if (
                !hasApiControllerAttr
                && !classSymbol.Name.EndsWith("Controller", StringComparison.Ordinal)
            )
                return null;

            return ControllerModel.Skipped(
                controllerName,
                controllerFullName,
                "no action matched an HTTP verb",
                DiagnosticModel.Create(
                    Diagnostics.ControllerMapsNoAction,
                    IdentifierLocation(classSymbol),
                    controllerFullName
                )
            );
        }

        var routePrefix = GetRoutePrefix(classDecl, classSymbol);

        var isStatic = classSymbol.IsStatic;
        // Prefer constructor with [SvcConstructor], otherwise first public ctor.
        var ctor = classSymbol
            .Constructors.Where(c => c.DeclaredAccessibility == Accessibility.Public)
            .OrderByDescending(c =>
                c.GetAttributes().Any(a => a.AttributeClass?.Name == "SvcConstructorAttribute")
            )
            .FirstOrDefault();
        var constructorParameters = DescribeParameters(
            ctor?.Parameters ?? ImmutableArray<IParameterSymbol>.Empty
        );

        return new ControllerModel(
            controllerName,
            controllerFullName,
            routePrefix,
            new EquatableArray<MethodModel>(methods.ToArray()),
            isStatic,
            constructorParameters,
            new EquatableArray<DiagnosticModel>(diagnostics.ToArray())
        );
    }

    /// <summary>
    /// Reads everything the emitter needs from one action <em>here</em>, while a
    /// <see cref="SemanticModel"/> is still in hand, and returns it as a value.
    /// <para>
    /// This is the transform's whole job since T5.6: the model that travels down the
    /// pipeline holds no <see cref="IMethodSymbol"/>, so a later run over unchanged source
    /// produces a model that compares equal to the previous one and the step is cached. The
    /// discipline that keeps it honest — every emitted string is computed from the symbol in
    /// this method, never from a symbol stored for later — is why the emitted text stays
    /// byte-identical.
    /// </para>
    /// </summary>
    private static MethodModel DescribeMethod(string httpMethod, string route, IMethodSymbol symbol)
    {
        var returnType = symbol.ReturnType;
        var isWebResult = ReturnsIWebResult(returnType);
        var returnsValue = returnType.SpecialType != SpecialType.System_Void;

        // Only read when it will be emitted: for a `void`/`Task` action the result type is
        // never spelled, and carrying a meaningless string would only widen the model.
        var resultTypeName = returnsValue
            ? returnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
            : "";
        var isAsync = false;

        if (returnType is INamedTypeSymbol named && named.Name is "Task" or "ValueTask")
        {
            isAsync = true;
            if (named.TypeArguments.Length == 1)
            {
                resultTypeName = named
                    .TypeArguments[0]
                    .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            }
            else
            {
                // `Task`/`ValueTask` with no result: awaited, nothing returned.
                returnsValue = false;
                resultTypeName = "";
            }
        }

        return new MethodModel(
            httpMethod,
            route,
            symbol.Name,
            symbol.IsStatic,
            isAsync,
            returnsValue,
            isWebResult,
            resultTypeName,
            DescribeParameters(symbol.Parameters)
        );
    }

    /// <summary>
    /// Spells every parameter as <c>(type, name, isComplex)</c> — the three facts the emitters
    /// and the route builder ask of a parameter. <c>IsComplex</c> is decided here because
    /// <see cref="IsComplexType(ITypeSymbol)"/> needs the symbol; the emitter only needs the
    /// answer.
    /// </summary>
    private static EquatableArray<ParameterModel> DescribeParameters(
        ImmutableArray<IParameterSymbol> parameters
    )
    {
        if (parameters.IsDefaultOrEmpty)
            return EquatableArray<ParameterModel>.Empty;

        var described = new ParameterModel[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            described[i] = new ParameterModel(
                parameters[i].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                parameters[i].Name,
                IsComplexType(parameters[i].Type)
            );
        }

        return new EquatableArray<ParameterModel>(described);
    }

    private static string? GetHttpMethod(MethodDeclarationSyntax method, IMethodSymbol methodSymbol)
    {
        // Check for [HttpGet], [HttpPost], etc. attributes
        foreach (var attr in methodSymbol.GetAttributes())
        {
            var name = attr.AttributeClass?.Name;
            switch (name)
            {
                case "HttpGetAttribute":
                    return "GET";
                case "HttpPostAttribute":
                    return "POST";
                case "HttpPutAttribute":
                    return "PUT";
                case "HttpDeleteAttribute":
                    return "DELETE";
                case "HttpPatchAttribute":
                    return "PATCH";
            }
        }

        // Convention: method name prefix
        var methodName = methodSymbol.Name;
        if (methodName.StartsWith("Get"))
            return "GET";
        if (methodName.StartsWith("Post"))
            return "POST";
        if (methodName.StartsWith("Put"))
            return "PUT";
        if (methodName.StartsWith("Delete"))
            return "DELETE";
        if (methodName.StartsWith("Patch"))
            return "PATCH";

        return null;
    }

    /// <summary>
    /// The action's own route segment, from the verb attribute or from the method name.
    /// <para>
    /// The attribute is read through the <em>semantic</em> model (task T5.7, audit F-56). Reading
    /// its syntax text (<c>arg.ToString().Trim('"')</c>) gave <c>[HttpGet(Routes.Posts)]</c> the
    /// route <c>"Routes.Posts"</c> — a literal path that no request can ever match, emitted with a
    /// clean build. <see cref="AttributeData.ConstructorArguments"/> carry the constant's value,
    /// which is the string the user wrote.
    /// </para>
    /// </summary>
    private static string GetRoute(IMethodSymbol methodSymbol)
    {
        // Check for [HttpGet("posts")] / [HttpGet(Routes.Posts)] attribute override. An attribute
        // written without parentheses ([HttpGet]) is filled with its parameter default, so the
        // first constructor argument is either the route or the empty string that means "use the
        // controller prefix".
        foreach (var attr in methodSymbol.GetAttributes())
        {
            if (!IsHttpVerbAttribute(attr.AttributeClass?.Name))
                continue;

            var argument = attr.ConstructorArguments.FirstOrDefault();
            return argument.Value as string ?? "";
        }

        // Convention: method name → path
        var methodName = methodSymbol.Name;
        foreach (var prefix in new[] { "Get", "Post", "Put", "Delete", "Patch" })
        {
            if (methodName.StartsWith(prefix))
            {
                methodName = methodName.Substring(prefix.Length);
                break;
            }
        }

        // Convert method name: GetUserById → /user/{id}
        var routeParams = new List<string>();
        foreach (var param in methodSymbol.Parameters)
        {
            // Simple types (int, string, Guid, etc.) become route parameters
            if (!IsComplexType(param.Type))
                routeParams.Add("{" + param.Name + "}");
        }

        // Strip trailing parameter name from method name if present
        var lastParam = methodSymbol.Parameters.LastOrDefault();
        if (
            lastParam != null
            && methodName.EndsWith(lastParam.Name, StringComparison.OrdinalIgnoreCase)
        )
        {
            methodName = methodName.Substring(0, methodName.Length - lastParam.Name.Length);
        }

        // If method name is empty after stripping prefix, omit the method path segment
        var route = string.IsNullOrEmpty(methodName) ? "" : ToKebabCase(methodName);
        if (routeParams.Count > 0)
            route += "/" + string.Join("/", routeParams);
        return route;
    }

    /// <summary>
    /// The five attributes that carry an HTTP verb — matched by class <em>name</em>, which is the
    /// convention documented on <c>PicoNode.Web.ControllerAttributes</c> (a sample may declare its
    /// own stubs, and this generator honours them).
    /// </summary>
    private static bool IsHttpVerbAttribute(string? attributeName) =>
        attributeName
            is "HttpGetAttribute"
                or "HttpPostAttribute"
                or "HttpPutAttribute"
                or "HttpDeleteAttribute"
                or "HttpPatchAttribute";

    private static string GetRoutePrefix(
        ClassDeclarationSyntax classDecl,
        INamedTypeSymbol classSymbol
    )
    {
        // Check for [Route("api/v2/users")] attribute
        foreach (var attr in classSymbol.GetAttributes())
        {
            if (attr.AttributeClass?.Name == "RouteAttribute")
            {
                var arg = attr.ConstructorArguments.FirstOrDefault();
                if (arg.Value is string route)
                {
                    // Normalise the leading slash (task T5.7): WebRouter rejects a pattern that
                    // does not start with '/' with an ArgumentException inside WebApp.Build(), so
                    // an attribute written as [Route("api/x")] used to take the app down at
                    // startup. `[Route("/")]` normalises to "/" rather than to "".
                    return "/" + route.TrimStart('/');
                }
            }
        }

        // Convention: UsersController → /api/users
        var name = classSymbol.Name;
        if (name.EndsWith("Controller"))
            name = name.Substring(0, name.Length - "Controller".Length);

        return "/api/" + ToKebabCase(name);
    }

    private static string ToKebabCase(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        var sb = new StringBuilder();
        for (var i = 0; i < input.Length; i++)
        {
            if (char.IsUpper(input[i]))
            {
                if (i > 0)
                    sb.Append('-');
                sb.Append(char.ToLowerInvariant(input[i]));
            }
            else
            {
                sb.Append(input[i]);
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// The identifier of a controller's generated endpoint stub, derived from the controller's
    /// <em>fully-qualified</em> name.
    /// <para>
    /// Keyed by the simple name — <c>controller.Name + "_Endpoints"</c> — the stub collided
    /// across namespaces: <c>Admin.UsersController</c> and <c>Public.UsersController</c> both
    /// produced a global <c>UsersController_Endpoints</c> in the same generated file, which is
    /// CS0101 ("the global namespace already contains a definition"), plus CS0111 and two
    /// CS0121s from the registrar — in a <em>single</em> compilation (audit F-53). The stub is
    /// emitted at global scope, so its name has to carry the namespace.
    /// </para>
    /// <para>
    /// Every character that cannot appear in an identifier becomes <c>_</c>. The
    /// <c>global::</c> prefix is dropped because it carries no identity; <c>.</c>, <c>+</c>,
    /// <c>&lt;</c>, <c>&gt;</c>, <c>,</c> and spaces all collapse to one <c>_</c> each. The
    /// mapping is not injective in pathological cases — a nested <c>B_C</c> reads like
    /// <c>C</c> inside namespace <c>B</c> — which the task report records rather than hides;
    /// the audit's shape only needs distinct namespaces.
    /// </para>
    /// </summary>
    private static string StubClassName(string fullyQualifiedName)
    {
        const string GlobalPrefix = "global::";
        var start = fullyQualifiedName.StartsWith(GlobalPrefix, StringComparison.Ordinal)
            ? GlobalPrefix.Length
            : 0;

        var sb = new StringBuilder(fullyQualifiedName.Length + 10);
        for (var i = start; i < fullyQualifiedName.Length; i++)
        {
            var c = fullyQualifiedName[i];
            sb.Append(char.IsLetterOrDigit(c) ? c : '_');
        }
        sb.Append("_Endpoints");
        return sb.ToString();
    }

    /// <summary>
    /// Reports every diagnostic the collected models carry, once per site.
    /// <para>
    /// This is the generator's only channel for telling the user something about code it did
    /// <em>not</em> map (task T5.7, audit F-55). Reporting happens in the source output because a
    /// <see cref="SourceProductionContext"/> exists only here — and, like the note it replaces, it
    /// happens before any early return, so the "nothing emittable" path still explains itself.
    /// </para>
    /// <para>
    /// Deduplicated by <see cref="DiagnosticModel.Key"/>, so two controllers that serialise the
    /// same DTO produce one warning at that DTO rather than one per controller.
    /// </para>
    /// </summary>
    private static void ReportDiagnostics(
        SourceProductionContext context,
        System.Collections.Immutable.ImmutableArray<ControllerModel> controllers
    )
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var controller in controllers)
        {
            foreach (var diagnostic in controller.Diagnostics)
            {
                if (!reported.Add(diagnostic.Key))
                    continue;

                var descriptor = Diagnostics.DescriptorFor(diagnostic.DescriptorId);
                if (descriptor is null)
                    continue;

                context.ReportDiagnostic(
                    Diagnostic.Create(descriptor, diagnostic.ToLocation(), diagnostic.Name)
                );
            }
        }
    }

    /// <summary>
    /// The type an action hands to <c>PicoJetson.JsonSerializer.SerializeToUtf8Bytes</c> that has
    /// no <c>[PicoJsonSerializable]</c> — or <c>null</c> when the action serialises nothing, or
    /// what it serialises is fine.
    /// <para>
    /// The position is the emitter's, not a guess: <c>void</c>/<c>Task</c>/<c>ValueTask</c> answer
    /// 204, an <c>IWebResult</c> is executed, and only what is left is serialised. Declared-here
    /// types only — a BCL type has no attribute to add, so warning about it would be noise (see
    /// <see cref="UnmarkedDeclaredType"/>).
    /// </para>
    /// </summary>
    private static INamedTypeSymbol? UnmarkedSerializedType(IMethodSymbol symbol)
    {
        var returnType = symbol.ReturnType;
        if (returnType.SpecialType == SpecialType.System_Void)
            return null;

        if (ReturnsIWebResult(returnType))
            return null;

        if (returnType is INamedTypeSymbol { Name: "Task" or "ValueTask" } task)
        {
            if (task.TypeArguments.Length != 1)
                return null;

            return UnmarkedDeclaredType(task.TypeArguments[0], symbol);
        }

        return UnmarkedDeclaredType(returnType, symbol);
    }

    /// <summary>
    /// The first type in <paramref name="type"/>'s own graph that is declared in this compilation
    /// and is not marked <c>[PicoJsonSerializable]</c>.
    /// <para>
    /// The graph is walked because a serializer is needed for the <em>arguments</em> too:
    /// <c>List&lt;PostDto&gt;</c> is serialised by needing <c>PostDto</c>'s serializer, and that is
    /// the type the attribute belongs on. The type itself is considered after its arguments, so a
    /// framework generic (<c>List&lt;&gt;</c>, <c>Dictionary&lt;,&gt;</c>) contributes nothing but
    /// what it is made of.
    /// </para>
    /// </summary>
    private static INamedTypeSymbol? UnmarkedDeclaredType(ITypeSymbol type, IMethodSymbol context)
    {
        if (type is IArrayTypeSymbol array)
            return UnmarkedDeclaredType(array.ElementType, context);

        if (type is not INamedTypeSymbol named)
            return null;

        foreach (var argument in named.TypeArguments)
        {
            var unmarked = UnmarkedDeclaredType(argument, context);
            if (unmarked is not null)
                return unmarked;
        }

        // Declared in *this* compilation: a type from a referenced project is that project's to
        // annotate, and a BCL type cannot be annotated at all.
        var declaredHere =
            named.TypeKind is TypeKind.Class or TypeKind.Struct
            && SymbolEqualityComparer.Default.Equals(
                named.ContainingAssembly,
                context.ContainingAssembly
            );

        if (!declaredHere)
            return null;

        var marked = named
            .GetAttributes()
            .Any(static a => a.AttributeClass?.Name == "PicoJsonSerializableAttribute");

        return marked ? null : named;
    }

    /// <summary>
    /// The identifier of a declaration — the place the user has to edit, so the place a diagnostic
    /// has to point at. A symbol with no source declaration has none, and
    /// <see cref="DiagnosticModel.Create"/> then refuses the diagnostic rather than reporting one
    /// nobody can navigate to.
    /// </summary>
    private static Location? IdentifierLocation(INamedTypeSymbol type)
    {
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is TypeDeclarationSyntax declaration)
                return declaration.Identifier.GetLocation();
        }

        return type.Locations.FirstOrDefault(static location => location.IsInSource);
    }

    private static void GenerateSources(
        SourceProductionContext context,
        System.Collections.Immutable.ImmutableArray<ControllerModel> controllers
    )
    {
        // Skipped controllers never reach an emitter: a stub for `ItemsController<T>` is
        // precisely the unbound `T` this fix exists to stop emitting.
        var emitted = controllers.Where(static c => c.SkipReason is null).ToArray();

        var registrarCode = new StringBuilder();
        registrarCode.AppendLine("#nullable enable");

        if (emitted.Length == 0)
        {
            // No controllers — use object parameter so this compiles even in projects
            // without PicoNode.Web reference (e.g., class libraries using the analyzer).
            registrarCode.AppendLine("public static class EndpointRegistrar");
            registrarCode.AppendLine("{");
            registrarCode.AppendLine("    public static void RegisterAll(object app)");
            registrarCode.AppendLine("    {");
            registrarCode.AppendLine("        // No controllers found — nothing to register");
            registrarCode.AppendLine("    }");
            registrarCode.AppendLine("}");
            context.AddSource("EndpointRegistrar.g.cs", registrarCode.ToString());
            return;
        }

        // Controllers exist — strongly-typed WebApp parameter
        registrarCode.AppendLine("using PicoNode.Web;");
        registrarCode.AppendLine();
        registrarCode.AppendLine("public static class EndpointRegistrar");
        registrarCode.AppendLine("{");
        registrarCode.AppendLine("    public static void RegisterAll(WebApp app)");
        registrarCode.AppendLine("    {");

        // ── the stub classes ──
        // Emitted with the FULL `global::` type names, exactly as before. The namespace aliases
        // and the shared helpers are decided afterwards, because whether an alias pays for
        // itself is a question about how often a namespace actually repeats — a fact only this
        // text can answer, and one that differs per project.
        var stubCode = new StringBuilder();
        var registrarMethods = new StringBuilder();
        var needed = new NeededHelpers();

        foreach (var controller in emitted)
        {
            var stubClassName = StubClassName(controller.FullName);

            stubCode.AppendLine($"    public static class {stubClassName}");
            stubCode.AppendLine("    {");
            stubCode.AppendLine($"        public static void Register(PicoNode.Web.WebApp app)");
            stubCode.AppendLine("        {");

            foreach (var method in controller.Methods)
            {
                var mapMethod = method.HttpMethod switch
                {
                    "GET" => "MapGet",
                    "POST" => "MapPost",
                    "PUT" => "MapPut",
                    "DELETE" => "MapDelete",
                    "PATCH" => "MapPatch",
                    _ => "MapGet",
                };

                // Ensure proper separator between prefix and method route
                var methodRoute = method.Route;
                // Empty method route (e.g. [HttpPost] without path arg) → use prefix as-is
                // Absolute route (starts with /) → replaces the prefix entirely
                // Relative route → appended with a slash separator
                var fullRoute =
                    string.IsNullOrEmpty(methodRoute) ? controller.RoutePrefix
                    : methodRoute.StartsWith("/") ? methodRoute
                    : controller.RoutePrefix + "/" + methodRoute;

                // The return shape was analysed in the transform (see DescribeMethod): the
                // emitter reads decisions, never a symbol.
                var returnsIWebResult = method.IsWebResult;
                var isAsync = method.IsAsync;
                var returnsValue = method.ReturnsValue;
                var resultTypeName = method.ResultTypeName;

                // `ctx`/`ct` are INFERRED from the delegate type (WebRequestHandler), which has
                // one signature: there is nothing to disambiguate, and 39 bytes per endpoint to
                // stop repeating.
                var asyncPrefix = isAsync ? "async " : "";
                stubCode.AppendLine(
                    $"            app.{mapMethod}(\"{fullRoute}\", {asyncPrefix}(ctx, ct) =>"
                );
                stubCode.AppendLine("            {");

                // Bind route parameters and DI services
                var callArgs = new List<string>();
                foreach (var param in method.Parameters)
                {
                    var typeName = param.TypeName;
                    var paramName = param.Name;

                    // Special parameter types passed directly, not resolved from DI
                    if (typeName == "global::PicoNode.Web.WebContext")
                    {
                        callArgs.Add("ctx");
                        continue;
                    }
                    if (typeName == "global::System.Threading.CancellationToken")
                    {
                        callArgs.Add("ct");
                        continue;
                    }

                    if (!param.IsComplex)
                    {
                        AppendRouteValueBinding(stubCode, typeName, paramName, needed);
                    }
                    else
                    {
                        // Complex type — resolve from DI. The cast is mandatory:
                        // ISvcScope.GetService returns object?, so an uncast result is CS1503
                        // the moment it is passed to the action's typed parameter (audit F-51).
                        // `D<T>(ctx)` is that same typed lookup: its `typeof(T)` operand is the
                        // only place the type still has to be spelled.
                        stubCode.AppendLine(
                            $"                var __{paramName} = D<{typeName}>(ctx);"
                        );
                    }
                    callArgs.Add($"__{paramName}");
                }

                // A static member needs no instance, and cannot have one (audit F-52).
                // A `static class` controller used to be treated as an instance: the
                // emitted `((StatusController)__controller).Get()` is CS0716 (cannot
                // convert to static type), and the `GetService` beside it would return
                // null, because a static controller is deliberately never registered in
                // DI (see the IsStatic skip in the registrations block below). A `static`
                // method on an ordinary controller produces the same defect as CS0176
                // ("cannot be accessed with an instance reference"), so the discriminator
                // is the member, not the class: `MethodModel.IsStatic` is true for both
                // shapes and false for every instance action.
                var invokeStatically = method.IsStatic;

                // No DI decision to make for a static target: a `static class` cannot
                // declare an instance constructor (CS0710/CS0711 — reported in the user's
                // own file before any generation), so there is no constructor injection to
                // honour and no instance to resolve. Action parameters are unaffected: a
                // complex parameter still resolves from DI below, which does not depend on
                // the controller instance. A static controller that needs a service must
                // therefore take it as an action parameter (or be made an instance
                // controller) — constructor injection is a compile error in its own source,
                // never something this generator silently drops.
                if (!invokeStatically)
                {
                    stubCode.AppendLine(
                        $"                var __controller = D<{controller.FullName}>(ctx);"
                    );
                }

                // An instance target needs no cast here: `D<T>` already returned T, so
                // `__controller` IS the controller type and `((X)__controller)` would be an
                // identity cast. (It was not redundant before — `GetService` returned `object`,
                // which is why every use site re-cast.) A static target is qualified by its full
                // name and called directly: no DI resolve, no `new`, no cast.
                var invocationTarget = invokeStatically ? controller.FullName : "__controller";

                var awaitPrefix = isAsync ? "await " : "";

                // The async/sync asymmetry is real and is preserved exactly: an `async` lambda
                // body returns an HttpResponse and the compiler wraps it into the
                // ValueTask<HttpResponse> the delegate wants, while a synchronous lambda IS that
                // ValueTask and needs `W(...)` — the same split the old per-site
                // `ValueTask.FromResult(...)` spelling made.
                if (!returnsValue)
                {
                    stubCode.AppendLine(
                        $"                {awaitPrefix}{invocationTarget}.{method.Name}({string.Join(", ", callArgs)});"
                    );
                    stubCode.AppendLine(
                        isAsync ? "                return E(204);" : "                return W(E(204));"
                    );
                }
                else if (returnsIWebResult)
                {
                    stubCode.AppendLine(
                        $"                var __result = ({resultTypeName}){awaitPrefix}{invocationTarget}.{method.Name}({string.Join(", ", callArgs)});"
                    );
                    stubCode.AppendLine(
                        isAsync
                            ? "                return __result.Execute(ctx);"
                            : "                return W(__result.Execute(ctx));"
                    );
                }
                else
                {
                    needed.JsonResponse = true;
                    stubCode.AppendLine(
                        $"                var __result = ({resultTypeName}){awaitPrefix}{invocationTarget}.{method.Name}({string.Join(", ", callArgs)});"
                    );
                    stubCode.AppendLine(
                        isAsync
                            ? "                return R(__result);"
                            : "                return W(R(__result));"
                    );
                }

                stubCode.AppendLine("            });");
                stubCode.AppendLine();
            }

            stubCode.AppendLine("        }");
            stubCode.AppendLine("    }");
            stubCode.AppendLine();

            registrarMethods.AppendLine($"        {stubClassName}.Register(app);");
        }

        // ── the aliases ──
        // One `using __Cn = <namespace>;` per controller namespace, kept ONLY where the
        // arithmetic says it pays: the line costs `len(ns) + 14` bytes, and each of the `count`
        // occurrences it rewrites saves `len(ns) - len(alias)`.
        //
        // A file-scoped alias, not `using global::Ns;`: it binds lexically to the type inside
        // this file, so a user type sharing a simple name with a controller cannot be picked up
        // instead. Longest namespace first, so a namespace that is a prefix of another is
        // rewritten once and the nested one then finds nothing left — correct either way, this
        // only makes the result deterministic.
        var aliases = new StringBuilder();
        var stubText = stubCode.ToString();
        var aliasIndex = 0;
        foreach (var ns in DistinctControllerNamespaces(emitted).OrderByDescending(n => n.Length))
        {
            var occurrences = CountOccurrences(stubText, ns + ".");
            if (occurrences == 0)
                continue;

            var alias = "__C" + aliasIndex.ToString(CultureInfo.InvariantCulture);
            if ((ns.Length - alias.Length) * occurrences <= ns.Length + 14)
                continue;

            aliases.AppendLine($"using {alias} = {ns};");
            stubText = stubText.Replace(ns + ".", alias + ".");
            aliasIndex++;
        }

        // ── the shared half ──
        // Every idiom below used to be spelled out once per endpoint. A `static` helper costs
        // what the inlined expression it replaces costs — the JIT inlines or declines to inline
        // either spelling — while nine copies of the 116-byte `NumberStyles.Integer,
        // CultureInfo.InvariantCulture` pair are eight copies of nothing.
        //
        // The helper class is `file`-scoped AND namespaced, and both halves are load-bearing:
        // `file` keeps it out of the assembly's surface (no CS0436 with an imported registrar),
        // and the namespace keeps it out of the declaration space a user's global type occupies.
        // Measured, not assumed — a `file static class` in the GLOBAL namespace does collide
        // (CS9071) with a user type of the same name; the same class inside a namespace does not.
        var endpointsCode = new StringBuilder();
        endpointsCode.AppendLine("using PicoNode.Web;");
        endpointsCode.AppendLine("using PicoNode.Http;");
        // A namespace ALIAS, not a `using System.Globalization;`: a using-directive is beaten by
        // any type of the same simple name in the global namespace, so a user `CultureInfo` would
        // silently re-bind the parse. The alias binds the namespace itself, which nothing shadows.
        endpointsCode.AppendLine("using __G = global::System.Globalization;");
        endpointsCode.Append(aliases);
        endpointsCode.AppendLine("using static PicoNode.Generated.__H;");
        endpointsCode.AppendLine();
        endpointsCode.AppendLine("// <auto-generated/>");
        endpointsCode.AppendLine("#nullable enable");
        AppendHelpers(endpointsCode, needed);
        endpointsCode.Append(stubText);

        // Append registrar methods from controllers to the EndpointRegistrar
        registrarCode.Append(registrarMethods);
        registrarCode.AppendLine("    }");
        registrarCode.AppendLine("}");

        // Add sources
        if (endpointsCode.Length > 0)
            context.AddSource("Controllers_Endpoints.g.cs", endpointsCode.ToString());

        context.AddSource("EndpointRegistrar.g.cs", registrarCode.ToString());

        // ── Generate DI registration for discovered controllers ──
        // Capability gate: this file is a [ModuleInitializer], so ILC keeps it — and the whole
        // SvcContainerAutoConfiguration registration path behind it — whether or not anything is
        // registered through it. The block below skips `IsStatic` controllers (a static class
        // cannot be DI-resolved), so a project whose controllers are ALL static emits an
        // initializer that registers nothing: pure dead weight in the AOT closure. Emit the file
        // only when there is at least one instance controller for it to register.
        if (!emitted.Any(static c => !c.IsStatic))
            return;

        // Two spellings are shortened here, both of them per-controller repetition of the same
        // long prefix: the `using` aliases remove `global::PicoDI.Abs.`, and `RegisterAll`'s
        // parameter relies on the `ISvcContainer` conversion the delegate expects.
        var diCode = new StringBuilder();
        diCode.AppendLine("// <auto-generated/>");
        diCode.AppendLine("#nullable enable");
        diCode.AppendLine("using PicoDI;");
        diCode.AppendLine("using PicoDI.Abs;");
        diCode.AppendLine();
        diCode.AppendLine("public static class ControllerServiceRegistrations");
        diCode.AppendLine("{");
        diCode.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
        diCode.AppendLine("    internal static void AutoRegisterControllerServices()");
        diCode.AppendLine("    {");
        diCode.AppendLine("        global::PicoDI.SvcContainerAutoConfiguration.RegisterConfigurator(");
        diCode.AppendLine("            \"generated::Controllers.Gen::ControllerServices\",");
        diCode.AppendLine("            static container => RegisterAll(container));");
        diCode.AppendLine("    }");
        diCode.AppendLine();
        diCode.AppendLine("    private static void RegisterAll(ISvcContainer container)");
        diCode.AppendLine("    {");

        foreach (var controller in emitted)
        {
            var fqn = controller.FullName;
            if (controller.IsStatic)
                continue;

            diCode.AppendLine("        container.Register(SvcDescriptor.Create(");
            diCode.AppendLine($"            typeof({fqn}),");

            if (controller.ConstructorParameters.IsEmpty)
            {
                diCode.AppendLine($"            static _ => new {fqn}(),");
            }
            else
            {
                diCode.AppendLine("            scope =>");
                diCode.AppendLine("            {");

                var ctorArgs = new List<string>();
                foreach (var param in controller.ConstructorParameters)
                {
                    var paramType = param.TypeName;
                    var paramName = param.Name;
                    // The cast is the paramType — `D<T>` cannot be reused here because the
                    // scope is an ISvcScope, not the WebContext's ISvcScope accessor, and the
                    // distinction is what keeps this path independent of a request.
                    diCode.AppendLine(
                        $"                var __{paramName} = ({paramType})scope.GetService(typeof({paramType}))!;"
                    );
                    ctorArgs.Add($"__{paramName}");
                }
                diCode.AppendLine($"                return new {fqn}({string.Join(", ", ctorArgs)});");
                diCode.AppendLine("            },");
            }

            diCode.AppendLine("            SvcLifetime.Scoped));");
            diCode.AppendLine();
        }

        diCode.AppendLine("    }");
        diCode.AppendLine("}");

        context.AddSource("ControllerServiceRegistrations.g.cs", diCode.ToString());
    }

    /// <summary>
    /// Emits the parameter binding for a simple-typed parameter: route value first, then query
    /// string, then 400 when neither carries the name — and, for a non-string type, a 404 when
    /// the located text does not parse.
    /// <para>
    /// Reason (audit F-02): a `[HttpPost]` action such as `Create(string title)` is emitted as the
    /// bare prefix route `/api/posts`, so `title` has NO route segment — the old unguarded
    /// `ctx.RouteValues["title"]` indexer threw KeyNotFoundException → 500. No `{title}` segment
    /// may be invented for it: RadixTree allows one parameter child per node, so
    /// `POST /api/posts/{title}` beside `DELETE /api/posts/{id}` aborts the router with
    /// "Duplicate route registration".
    /// </para>
    /// <para>
    /// Non-string simple types keep their TryParse guard and still answer 404 when the located
    /// value cannot be converted (PicoWeb has no route constraints, so {id} matches ANY segment —
    /// an unguarded Guid.Parse(img.png) threw FormatException → 500; regression: a browser
    /// requesting /fragments/sessions/img.png for a relative markdown image).
    /// </para>
    /// <para>
    /// The shape: the lookup is one call to the shared `LK`, the parse is one call to the
    /// per-type helper. Both replaced text that was identical at every endpoint, which is where
    /// this file's bytes went — 214 bytes per routed parameter, of which 116 were the
    /// `NumberStyles`/`CultureInfo` pair alone.
    /// </para>
    /// </summary>
    private static void AppendRouteValueBinding(
        StringBuilder code,
        string typeName,
        string paramName,
        NeededHelpers needed
    )
    {
        var isString = typeName is "string" or "global::System.String";

        // A string binds the located value directly; every other simple type needs the raw
        // string for TryParse plus the parsed local beside it.
        var local = "__" + paramName;
        if (!isString)
        {
            code.AppendLine(
                $"                if (!LK(ctx, \"{paramName}\", out var {local}_raw)) return W(E(400));"
            );
            AppendParseGuard(code, typeName, local + "_raw", local, needed);
            return;
        }

        code.AppendLine($"                if (!LK(ctx, \"{paramName}\", out var {local})) return W(E(400));");
    }

    /// <summary>
    /// The per-type parse guard: one `TryParse` overload, expressed through the shared helper
    /// where one exists and inline where the type needs its own overload.
    /// <para>
    /// Every branch keeps the exact call the type selected before, including the culture and the
    /// `NumberStyles` combination — `Float | AllowThousands` for the floating types is not the
    /// same parse as `Integer` for the integral ones, and collapsing them onto one helper would
    /// have been a behaviour change wearing a byte count.
    /// </para>
    /// </summary>
    private static void AppendParseGuard(
        StringBuilder code,
        string typeName,
        string rawLocal,
        string local,
        NeededHelpers needed
    )
    {
        var parse = typeName switch
        {
            "int" or "global::System.Int32" => "Pi(" + rawLocal + ", out var " + local + ")",
            // Every other integral type has no shared helper: each would need its own overload
            // and the sample maps one int and nothing else. Inline is smaller here, and the
            // alias `using PicoNode.Generated.__H;` makes the pair below 96 bytes instead of 116.
            "long" or "global::System.Int64" =>
                $"long.TryParse({rawLocal}, __G.NumberStyles.Integer, __G.CultureInfo.InvariantCulture, out var {local})",
            "short" or "global::System.Int16" =>
                $"short.TryParse({rawLocal}, __G.NumberStyles.Integer, __G.CultureInfo.InvariantCulture, out var {local})",
            "ushort" or "global::System.UInt16" =>
                $"ushort.TryParse({rawLocal}, __G.NumberStyles.Integer, __G.CultureInfo.InvariantCulture, out var {local})",
            "uint" or "global::System.UInt32" =>
                $"uint.TryParse({rawLocal}, __G.NumberStyles.Integer, __G.CultureInfo.InvariantCulture, out var {local})",
            "ulong" or "global::System.UInt64" =>
                $"ulong.TryParse({rawLocal}, __G.NumberStyles.Integer, __G.CultureInfo.InvariantCulture, out var {local})",
            "byte" or "global::System.Byte" =>
                $"byte.TryParse({rawLocal}, __G.NumberStyles.Integer, __G.CultureInfo.InvariantCulture, out var {local})",
            "sbyte" or "global::System.SByte" =>
                $"sbyte.TryParse({rawLocal}, __G.NumberStyles.Integer, __G.CultureInfo.InvariantCulture, out var {local})",
            "float" or "global::System.Single" =>
                $"float.TryParse({rawLocal}, __G.NumberStyles.Float | __G.NumberStyles.AllowThousands, __G.CultureInfo.InvariantCulture, out var {local})",
            "double" or "global::System.Double" =>
                $"double.TryParse({rawLocal}, __G.NumberStyles.Float | __G.NumberStyles.AllowThousands, __G.CultureInfo.InvariantCulture, out var {local})",
            "decimal" or "global::System.Decimal" =>
                $"decimal.TryParse({rawLocal}, __G.NumberStyles.Float | __G.NumberStyles.AllowThousands, __G.CultureInfo.InvariantCulture, out var {local})",
            "bool" or "global::System.Boolean" => $"bool.TryParse({rawLocal}, out var {local})",
            "char" or "global::System.Char" => $"char.TryParse({rawLocal}, out var {local})",
            "global::System.Guid" => $"global::System.Guid.TryParse({rawLocal}, out var {local})",
            "global::System.DateTime" =>
                $"global::System.DateTime.TryParse({rawLocal}, __G.CultureInfo.InvariantCulture, __G.DateTimeStyles.None, out var {local})",
            "global::System.DateTimeOffset" =>
                $"global::System.DateTimeOffset.TryParse({rawLocal}, __G.CultureInfo.InvariantCulture, __G.DateTimeStyles.None, out var {local})",
            "global::System.TimeSpan" =>
                $"global::System.TimeSpan.TryParse({rawLocal}, __G.CultureInfo.InvariantCulture, out var {local})",
            "global::System.DateOnly" =>
                $"global::System.DateOnly.TryParse({rawLocal}, __G.CultureInfo.InvariantCulture, __G.DateTimeStyles.None, out var {local})",
            "global::System.TimeOnly" =>
                $"global::System.TimeOnly.TryParse({rawLocal}, __G.CultureInfo.InvariantCulture, __G.DateTimeStyles.None, out var {local})",
            _ => $"System.Enum.TryParse<{typeName}>({rawLocal}, out var {local})",
        };

        if (typeName is "int" or "global::System.Int32")
            needed.ParseInt = true;

        code.AppendLine($"                if (!{parse}) return W(E(404));");
    }

    /// <summary>
    /// Which shared helpers a given emission actually needs.
    /// <para>
    /// Only two are conditional. The route/query lookup, the DI resolve, the empty answer and the
    /// `ValueTask` wrapper are emitted always — they are ~330 bytes in total and every project
    /// this generator runs for maps at least one action, so gating them would trade four flags
    /// and four branches for a guarantee that does not exist. The parse guard and the
    /// serialize-200 pair are a different matter: a project with no numeric parameter and no DTO
    /// return would pay ~300 bytes for helpers it never calls, and their absence is exactly
    /// measurable in the tests.
    /// </para>
    /// </summary>
    private sealed class NeededHelpers
    {
        /// <summary>The numeric parse guard, which only a numeric/`Guid`/`Date*` parameter needs.</summary>
        internal bool ParseInt;

        /// <summary>Serialize-and-answer-200, which only a non-`IWebResult` return needs.</summary>
        internal bool JsonResponse;
    }

    /// <summary>
    /// Appends the `__H` helper class — the half of the file that is paid for once.
    /// <para>
    /// Everything here is `internal` inside a `file` class, so it is unreachable from any other
    /// file by construction, and every signature keeps the exact expression the emitters used to
    /// inline: `D&lt;T&gt;` is `(T)ctx.Services.GetService(typeof(T))!`, `LK` is the
    /// `RouteValues`-then-`Query` pair, `parse` is the `TryParse` overload the type selected.
    /// </para>
    /// </summary>
    private static void AppendHelpers(StringBuilder code, NeededHelpers needed)
    {
        code.AppendLine();
        code.AppendLine("namespace PicoNode.Generated");
        code.AppendLine("{");
        code.AppendLine("    file static class __H");
        code.AppendLine("    {");
        code.AppendLine("        internal static bool LK(WebContext c, string n, out string v)");
        code.AppendLine("        {");
        code.AppendLine(
            "            if (c.RouteValues.TryGetValue(n, out var s) || c.Query.TryGetValue(n, out s))"
        );
        code.AppendLine("            {");
        code.AppendLine("                v = s;");
        code.AppendLine("                return true;");
        code.AppendLine("            }");
        code.AppendLine("            v = null!;");
        code.AppendLine("            return false;");
        code.AppendLine("        }");
        code.AppendLine();
        code.AppendLine("        internal static T D<T>(WebContext c) => (T)c.Services.GetService(typeof(T))!;");
        code.AppendLine();

        if (needed.ParseInt)
        {
            code.AppendLine("        internal static bool Pi(string? s, out int v) =>");
            code.AppendLine(
                "            int.TryParse(s, __G.NumberStyles.Integer, __G.CultureInfo.InvariantCulture, out v);"
            );
            code.AppendLine();
        }

        code.AppendLine("        internal static HttpResponse E(int s) => PicoWeb.Results.Empty(s);");
        code.AppendLine();
        code.AppendLine(
            "        internal static ValueTask<HttpResponse> W(HttpResponse r) => ValueTask.FromResult(r);"
        );
        code.AppendLine();

        if (needed.JsonResponse)
        {
            code.AppendLine("        internal static HttpResponse R<T>(T r) =>");
            code.AppendLine(
                "            PicoWeb.Results.Json(200, PicoJetson.JsonSerializer.SerializeToUtf8Bytes(r));"
            );
            code.AppendLine();
        }

        code.AppendLine("    }");
        code.AppendLine("}");
        code.AppendLine();
    }

    /// <summary>
    /// Every distinct namespace a controller lives in, in discovery order. The alias search walks
    /// namespaces, not types, because an alias binds a namespace and a type's full name is that
    /// namespace plus its own name.
    /// </summary>
    private static IEnumerable<string> DistinctControllerNamespaces(
        IEnumerable<ControllerModel> controllers
    )
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var controller in controllers)
        {
            var fullName = controller.FullName;
            var lastDot = fullName.LastIndexOf('.');
            if (lastDot <= 0)
                continue;

            var ns = fullName.Substring(0, lastDot);
            if (seen.Add(ns))
                yield return ns;
        }
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    private static bool ReturnsIWebResult(ITypeSymbol returnType)
    {
        if (returnType is not INamedTypeSymbol named)
            return false;

        bool ImplementsIWebResult(INamedTypeSymbol t) =>
            t.AllInterfaces.Any(i =>
                i.Name == "IWebResult" && i.ContainingNamespace.ToDisplayString() == "PicoNode.Web"
            )
            || (
                t.Name == "IWebResult" && t.ContainingNamespace.ToDisplayString() == "PicoNode.Web"
            );

        if (ImplementsIWebResult(named))
            return true;

        if (
            (named.Name is "ValueTask" or "Task")
            && named.TypeArguments.Length == 1
            && named.TypeArguments[0] is INamedTypeSymbol inner
        )
        {
            return ImplementsIWebResult(inner);
        }

        return false;
    }

    private static bool IsComplexType(ITypeSymbol type)
    {
        if (type.SpecialType != SpecialType.None)
            return false;
        if (type.TypeKind == TypeKind.Enum)
            return false;
        var name = type.ToDisplayString();
        var fqName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        if (
            name
                is "string"
                    or "bool"
                    or "int"
                    or "long"
                    or "double"
                    or "float"
                    or "decimal"
                    or "char"
                    or "byte"
                    or "short"
                    or "uint"
                    or "ulong"
                    or "ushort"
                    or "sbyte"
                    or "Guid"
                    or "DateTime"
                    or "DateTimeOffset"
                    or "DateOnly"
                    or "TimeOnly"
                    or "TimeSpan"
            || fqName
                is "global::System.Guid"
                    or "global::System.DateTime"
                    or "global::System.DateTimeOffset"
                    or "global::System.DateOnly"
                    or "global::System.TimeOnly"
                    or "global::System.TimeSpan"
        )
            return false;
        return true;
    }
}

/// <summary>
/// The project-level questions, asked as values.
/// <para>
/// This is what replaced carrying a <see cref="Compilation"/> through the pipeline (task T5.6).
/// A compilation is not a comparable value — and everything reachable from it (symbols, syntax
/// trees) drags the whole graph along — so a step that hands one on can never be cached. Here
/// it is read in one <c>Select</c> and reduced to two bools immediately; nothing downstream
/// ever sees it again.
/// </para>
/// <para>
/// A <c>record</c> for the same reason as the models below: the driver decides whether a step
/// is cached by comparing the value it produced with the previous one, so a value without
/// structural equality is a step that always re-runs.
/// </para>
/// </summary>
internal sealed record CompilationState
{
    /// <summary>
    /// ConsoleApplication / WindowsApplication that references <c>PicoNode.Web</c> — the two
    /// conditions for generating endpoints at all, kept together because nothing ever asks
    /// about one of them alone.
    /// </summary>
    public bool CanHostEndpoints { get; }

    /// <summary>
    /// An <c>EndpointRegistrar</c> already exists in this compilation — typically an Exe that
    /// references another app's generated public registrar.
    /// </summary>
    public bool HasEndpointRegistrar { get; }

    public CompilationState(bool canHostEndpoints, bool hasEndpointRegistrar)
    {
        CanHostEndpoints = canHostEndpoints;
        HasEndpointRegistrar = hasEndpointRegistrar;
    }
}

/// <summary>
/// One discovered controller, described entirely by values.
/// <para>
/// Nothing here is a symbol, a syntax node or a compilation: every string the emitter needs is
/// spelled out in the transform (<c>DescribeMethod</c>), which is what makes two runs over
/// unchanged source produce <em>equal</em> models and lets the driver cache the step. The
/// equality is the record's synthesized one — every property, including the two
/// <see cref="EquatableArray{T}"/> collections, compares by value — so a field added here is
/// part of the comparison automatically instead of being the next thing someone forgets.
/// </para>
/// </summary>
internal sealed record ControllerModel
{
    /// <summary>The simple name, kept for diagnostics and readable step output.</summary>
    public string Name { get; }

    /// <summary>The fully-qualified name, exactly as it is emitted (<c>global::Ns.Type</c>).</summary>
    public string FullName { get; }

    /// <summary>The route prefix, from <c>[Route]</c> or the <c>XxxController</c> convention.</summary>
    public string RoutePrefix { get; }

    public EquatableArray<MethodModel> Methods { get; }

    public bool IsStatic { get; }

    /// <summary>
    /// The injected constructor parameters, already spelled as
    /// <c>(type, name, isComplex)</c> — the emitters never need the symbol they came from.
    /// </summary>
    public EquatableArray<ParameterModel> ConstructorParameters { get; }

    /// <summary>
    /// Why this controller is <em>not</em> emitted, or <c>null</c> when it is. A skipped model
    /// carries no methods and reaches no emitter (see <c>GenerateSources</c>); it exists so the
    /// skip is a value in the pipeline rather than a silent <c>return null</c>. What the user
    /// actually sees is the <see cref="Diagnostics"/> entry beside it (task T5.7).
    /// </summary>
    public string? SkipReason { get; }

    /// <summary>
    /// What to report about this controller, as values: a skipped controller's reason
    /// (<c>PCW001</c>/<c>PCW002</c>), or a serialisation problem in one of its actions
    /// (<c>PCW003</c>). Empty for the ordinary case.
    /// </summary>
    public EquatableArray<DiagnosticModel> Diagnostics { get; }

    public ControllerModel(
        string name,
        string fullName,
        string routePrefix,
        EquatableArray<MethodModel> methods,
        bool isStatic,
        EquatableArray<ParameterModel> constructorParameters,
        EquatableArray<DiagnosticModel> diagnostics,
        string? skipReason = null
    )
    {
        Name = name;
        FullName = fullName;
        RoutePrefix = routePrefix;
        Methods = methods;
        IsStatic = isStatic;
        ConstructorParameters = constructorParameters;
        Diagnostics = diagnostics;
        SkipReason = skipReason;
    }

    /// <summary>A controller that matched the predicate but cannot be emitted.</summary>
    public static ControllerModel Skipped(
        string name,
        string fullName,
        string reason,
        DiagnosticModel? diagnostic
    ) =>
        new(
            name,
            fullName,
            "",
            EquatableArray<MethodModel>.Empty,
            false,
            EquatableArray<ParameterModel>.Empty,
            diagnostic is null
                ? EquatableArray<DiagnosticModel>.Empty
                : new EquatableArray<DiagnosticModel>([diagnostic]),
            reason
        );
}

/// <summary>
/// One mapped action, as values. The decisions the emitter makes — <c>async</c> or not, does it
/// return a value, is that value an <c>IWebResult</c>, what is the result type spelled as — are
/// made in the transform, where the <see cref="IMethodSymbol"/> still exists.
/// <para>
/// This record used to hold that <see cref="IMethodSymbol"/> itself. That single field is what
/// made the whole pipeline non-incremental: a symbol is not comparable, so every model was
/// "new" on every run and every emitter below it re-ran on every keystroke.
/// </para>
/// </summary>
internal sealed record MethodModel
{
    /// <summary><c>GET</c> / <c>POST</c> / <c>PUT</c> / <c>DELETE</c> / <c>PATCH</c>.</summary>
    public string HttpMethod { get; }

    /// <summary>The action's own route segment, before the controller prefix is applied.</summary>
    public string Route { get; }

    /// <summary>The C# member name to invoke.</summary>
    public string Name { get; }

    /// <summary>
    /// A <c>static</c> member is invoked through its type, not through the resolved instance —
    /// the discriminator is the member, not the class (audit F-52).
    /// </summary>
    public bool IsStatic { get; }

    /// <summary>
    /// The declared return type is <c>Task</c>/<c>ValueTask</c>, so the lambda is <c>async</c>.
    /// </summary>
    public bool IsAsync { get; }

    /// <summary>
    /// The action produces a value to execute or serialise. <c>false</c> for <c>void</c>,
    /// <c>Task</c> and <c>ValueTask</c> — the emitted body then answers 204.
    /// </summary>
    public bool ReturnsValue { get; }

    /// <summary>
    /// The returned value implements <c>PicoNode.Web.IWebResult</c>, so the emitted body calls
    /// <c>.Execute(ctx)</c> instead of serialising.
    /// </summary>
    public bool IsWebResult { get; }

    /// <summary>
    /// The result type, spelled with <c>SymbolDisplayFormat.FullyQualifiedFormat</c> (the
    /// <c>Task</c>/<c>ValueTask</c> wrapper already unwrapped). Empty when
    /// <see cref="ReturnsValue"/> is false — it is never emitted in that case.
    /// </summary>
    public string ResultTypeName { get; }

    public EquatableArray<ParameterModel> Parameters { get; }

    public MethodModel(
        string httpMethod,
        string route,
        string name,
        bool isStatic,
        bool isAsync,
        bool returnsValue,
        bool isWebResult,
        string resultTypeName,
        EquatableArray<ParameterModel> parameters
    )
    {
        HttpMethod = httpMethod;
        Route = route;
        Name = name;
        IsStatic = isStatic;
        IsAsync = isAsync;
        ReturnsValue = returnsValue;
        IsWebResult = isWebResult;
        ResultTypeName = resultTypeName;
        Parameters = parameters;
    }
}

/// <summary>
/// One parameter of an action or of the injected constructor, as values: the type exactly as it
/// is emitted, the name, and the one classification the emitter needs instead of the type
/// symbol (<see cref="IsComplex"/> — see <c>IsComplexType</c>).
/// </summary>
internal sealed record ParameterModel
{
    /// <summary>The type, spelled with <c>SymbolDisplayFormat.FullyQualifiedFormat</c>.</summary>
    public string TypeName { get; }

    public string Name { get; }

    /// <summary>
    /// Not a simple/bindable type: it is resolved from DI (and cast) rather than parsed out of
    /// the route or the query string.
    /// </summary>
    public bool IsComplex { get; }

    public ParameterModel(string typeName, string name, bool isComplex)
    {
        TypeName = typeName;
        Name = name;
        IsComplex = isComplex;
    }
}
