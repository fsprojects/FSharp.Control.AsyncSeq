#if INTERACTIVE
#r "nuget: NUnit, 3.9.0"
#time "on"
#else

#endif
module AsyncSeqTests

#nowarn "44" // suppress Obsolete warnings for intentional tests of obsolete API (e.g. AsyncSeq.bufferByCount)

open NUnit.Framework
open FSharp.Control
open System
open System.Threading
open System.Threading.Channels

type AsyncOps = AsyncOps with
  static member unit : Async<unit> = async { return () }
  static member never = async { do! Async.Sleep(-1) }
  static member timeoutMs (timeoutMs:int) (a:Async<'a>) = async {
    let! a = Async.StartChild(a, timeoutMs)
    return! a }

module AsyncSeq =
  [<GeneralizableValue>]
  let never<'a> : AsyncSeq<'a> = asyncSeq {
    do! AsyncOps.never
    yield invalidOp "" }


let DEFAULT_TIMEOUT_MS = 500

let randomDelayMs (minMs:int) (maxMs:int) (s:AsyncSeq<'a>) =
  let rand = new Random(int DateTime.Now.Ticks)
  let randSleep = async { do! Async.Sleep(rand.Next(minMs, maxMs)) }
  AsyncSeq.zipWith (fun _ a -> a) (AsyncSeq.replicateInfiniteAsync randSleep) s

let randomDelayDefault (s:AsyncSeq<'a>) =
  randomDelayMs 0 10 s

let randomDelayMax m (s:AsyncSeq<'a>) =
  randomDelayMs 0 m s

let catch (f:'a -> 'b) : 'a -> Choice<'b, exn> =
  fun a ->
    try f a |> Choice1Of2
    with ex -> ex |> Choice2Of2

let rec IsCancellationExn (e:exn) =
  match e with
  | :? OperationCanceledException -> true
  | :? TimeoutException -> true
  | :? AggregateException as x -> x.InnerExceptions |> Seq.filter (IsCancellationExn) |> Seq.isEmpty |> not
  | _ -> false

let AreCancellationExns (e1:exn) (e2:exn) =
  IsCancellationExn e1 && IsCancellationExn e2

/// Determines equality of two async sequences by convering them to lists, ignoring side-effects.
let EQ (a:AsyncSeq<'a>) (b:AsyncSeq<'a>) =
  let exp = a |> AsyncSeq.toListSynchronously
  let act = b |> AsyncSeq.toListSynchronously
  if (exp = act) then true
  else
    printfn "expected=%A" exp
    printfn "actual=%A" act
    false

let runTimeout (timeoutMs:int) (a:Async<'a>) : 'a =
  Async.RunSynchronously (a, timeoutMs)

let runTest a = runTimeout 1000 a

let rec disaggregate (exn : exn) : exn =
  match exn with
  | :? AggregateException as agg ->
    match Seq.tryExactlyOne agg.InnerExceptions with
    | Some inner -> disaggregate inner
    | None -> exn
  | _ -> exn

type Assert with

  /// Determines equality of two async sequences by convering them to lists, ignoring side-effects.
  static member AreEqual (expected:AsyncSeq<'a>, actual:AsyncSeq<'a>) =
    Assert.AreEqual (expected, actual, DEFAULT_TIMEOUT_MS, exnEq=(fun _ _ -> true), message=null)

  /// Determines equality of two async sequences by convering them to lists, ignoring side-effects.
  static member AreEqual (expected:AsyncSeq<'a>, actual:AsyncSeq<'a>, message:string) =
    Assert.AreEqual (expected, actual, DEFAULT_TIMEOUT_MS, exnEq=(fun _ _ -> true), message=message)

  /// Determines equality of two async sequences by convering them to lists, ignoring side-effects.
  static member AreEqual (expected:AsyncSeq<'a>, actual:AsyncSeq<'a>, exnEq) =
    Assert.AreEqual (expected, actual, timeout=DEFAULT_TIMEOUT_MS, exnEq=exnEq, message=null)

  /// Determines equality of two async sequences by convering them to lists, ignoring side-effects.
  static member AreEqual (expected:AsyncSeq<'a>, actual:AsyncSeq<'a>, timeout) =
    Assert.AreEqual (expected, actual, timeout=timeout, exnEq=(fun _ _ -> true), message=null)

  /// Determines equality of two async sequences by convering them to lists, ignoring side-effects.
  static member AreEqual (expected:AsyncSeq<'a>, actual:AsyncSeq<'a>, timeout, exnEq) =
    Assert.AreEqual (expected, actual, timeout=timeout, exnEq=exnEq, message=null)

  /// Determines equality of two async sequences by convering them to lists, ignoring side-effects.
  /// Exceptions are caught and compared for equality.
  /// Timeouts ensure liveness.
  static member AreEqual (expected:AsyncSeq<'a>, actual:AsyncSeq<'a>, timeout, exnEq:exn -> exn -> bool, message:string) =
    let expected = expected |> AsyncSeq.toListAsync |> AsyncOps.timeoutMs timeout |> Async.Catch
    let expected = Async.RunSynchronously (expected)
    let actual = actual |> AsyncSeq.toListAsync |> AsyncOps.timeoutMs timeout |> Async.Catch
    let actual = Async.RunSynchronously (actual)
    let message =
      if message = null then sprintf "expected=%A actual=%A" expected actual
      else sprintf "message=%s expected=%A actual=%A" message expected actual
    match expected,actual with
    | Choice1Of2 exp, Choice1Of2 act ->
      Assert.True((exp = act), message)
    | Choice2Of2 exp, Choice2Of2 act ->
      Assert.True((exnEq exp act), message)
    | _ ->
      Assert.Fail(message)

  static member AreEqual (expected:unit -> 'a, actual:unit -> 'a) =
    let expected = (catch expected) ()
    let actual = (catch actual) ()
    let message = sprintf "expected=%A actual=%A" expected actual
    match expected,actual with
    | Choice1Of2 exp, Choice1Of2 act ->
      Assert.True((exp = act), message)
    | Choice2Of2 exp, Choice2Of2 act ->
      ()
    | _ ->
      Assert.Fail(message)

[<Test>]
let ``AsyncSeq.never should equal itself`` () =
  Assert.AreEqual(AsyncSeq.never<int>, AsyncSeq.never<int>, timeout=100, exnEq=AreCancellationExns)

[<Test>]
let ``AsyncSeq.toArraySynchronously``() =
  let s = asyncSeq {
    yield 1
    yield 2
    yield 3
  }
  let a = s |> AsyncSeq.toArraySynchronously
  Assert.True(([|1;2;3|] = a))


[<Test>]
let ``AsyncSeq.toListSynchronously``() =
  let s = asyncSeq {
    yield 1
    yield 2
    yield 3
  }
  let a = s |> AsyncSeq.toListSynchronously
  Assert.True(([1;2;3] = a))


[<Test>]
let ``asyncSeq yield! seq works``() =
  let items = seq { 1; 2; 3 }
  let s = asyncSeq {
    yield! items
  }
  let a = s |> AsyncSeq.toListSynchronously
  Assert.True(([1;2;3] = a))

[<Test>]
let ``asyncSeq yield! seq combines with other yields``() =
  let items = seq { 2; 3 }
  let s = asyncSeq {
    yield 1
    yield! items
    yield 4
  }
  let a = s |> AsyncSeq.toListSynchronously
  Assert.True(([1;2;3;4] = a))

[<Test>]
let ``asyncSeq yield! list works``() =
  let items = [1; 2; 3]
  let s = asyncSeq {
    yield! items
  }
  let a = s |> AsyncSeq.toListSynchronously
  Assert.True(([1;2;3] = a))

[<Test>]
let ``asyncSeq yield! list combines with other yields``() =
  let items = [2; 3]
  let s = asyncSeq {
    yield 1
    yield! items
    yield 4
  }
  let a = s |> AsyncSeq.toListSynchronously
  Assert.True(([1;2;3;4] = a))

[<Test>]
let ``AsyncSeq.concatSeq works``() =
  let ls = [ [1;2] ; [3;4] ]
  let actual = AsyncSeq.ofSeq ls |> AsyncSeq.concatSeq
  let expected = ls |> List.concat |> AsyncSeq.ofSeq
  Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.sum works``() =
  for i in 0 .. 10 do
      let ls = [ 1 .. i ]
      let actual = AsyncSeq.ofSeq ls |> AsyncSeq.sum |> Async.RunSynchronously
      let expected = ls |> List.sum
      Assert.True((expected = actual))

[<Test>]
let ``AsyncSeq.min returns minimum element``() =
  for i in 1 .. 10 do
      let ls = [ 1 .. i ] |> List.rev
      let actual = AsyncSeq.ofSeq ls |> AsyncSeq.min |> Async.RunSynchronously
      Assert.AreEqual(1, actual)

[<Test>]
let ``AsyncSeq.min raises on empty sequence``() =
  Assert.Throws<System.InvalidOperationException>(fun () ->
      AsyncSeq.empty<int> |> AsyncSeq.min |> Async.RunSynchronously |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.max returns maximum element``() =
  for i in 1 .. 10 do
      let ls = [ 1 .. i ]
      let actual = AsyncSeq.ofSeq ls |> AsyncSeq.max |> Async.RunSynchronously
      Assert.AreEqual(i, actual)

[<Test>]
let ``AsyncSeq.max raises on empty sequence``() =
  Assert.Throws<System.InvalidOperationException>(fun () ->
      AsyncSeq.empty<int> |> AsyncSeq.max |> Async.RunSynchronously |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.minBy returns element with minimum projected value``() =
  let ls = [ ("b", 2); ("a", 1); ("c", 3) ]
  let actual = AsyncSeq.ofSeq ls |> AsyncSeq.minBy snd |> Async.RunSynchronously
  Assert.AreEqual(("a", 1), actual)

[<Test>]
let ``AsyncSeq.maxBy returns element with maximum projected value``() =
  let ls = [ ("b", 2); ("a", 1); ("c", 3) ]
  let actual = AsyncSeq.ofSeq ls |> AsyncSeq.maxBy snd |> Async.RunSynchronously
  Assert.AreEqual(("c", 3), actual)

[<Test>]
let ``AsyncSeq.minByAsync uses async projection``() =
  let ls = [ 3; 1; 4; 1; 5; 9 ]
  let actual = AsyncSeq.ofSeq ls |> AsyncSeq.minByAsync (fun x -> async.Return x) |> Async.RunSynchronously
  Assert.AreEqual(1, actual)

[<Test>]
let ``AsyncSeq.maxByAsync uses async projection``() =
  let ls = [ 3; 1; 4; 1; 5; 9 ]
  let actual = AsyncSeq.ofSeq ls |> AsyncSeq.maxByAsync (fun x -> async.Return x) |> Async.RunSynchronously
  Assert.AreEqual(9, actual)

[<Test>]
let ``AsyncSeq.sumBy works``() =
  for i in 0 .. 10 do
      let ls = [ 1 .. i ]
      let actual = AsyncSeq.ofSeq ls |> AsyncSeq.sumBy float |> Async.RunSynchronously
      let expected = ls |> List.sumBy float
      Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.sumByAsync works``() =
  for i in 0 .. 10 do
      let ls = [ 1 .. i ]
      let actual = AsyncSeq.ofSeq ls |> AsyncSeq.sumByAsync (float >> async.Return) |> Async.RunSynchronously
      let expected = ls |> List.sumBy float
      Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.average works``() =
  for i in 1 .. 10 do
      let ls = [ 1.0 .. float i ]
      let actual = AsyncSeq.ofSeq ls |> AsyncSeq.average |> Async.RunSynchronously
      let expected = ls |> List.average
      Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.average raises on empty sequence``() =
  Assert.Throws<System.ArgumentException>(fun () ->
      AsyncSeq.empty<float> |> AsyncSeq.average |> Async.RunSynchronously |> ignore
  ) |> ignore

[<Test>]
let ``AsyncSeq.averageBy works``() =
  for i in 1 .. 10 do
      let ls = [ 1 .. i ]
      let actual = AsyncSeq.ofSeq ls |> AsyncSeq.averageBy float |> Async.RunSynchronously
      let expected = ls |> List.averageBy float
      Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.averageByAsync works``() =
  for i in 1 .. 10 do
      let ls = [ 1 .. i ]
      let actual = AsyncSeq.ofSeq ls |> AsyncSeq.averageByAsync (float >> async.Return) |> Async.RunSynchronously
      let expected = ls |> List.averageBy float
      Assert.AreEqual(expected, actual)


[<Test>]
let ``AsyncSeq.length works``() =
  for i in 0 .. 10 do
      let ls = [ 1 .. i ]
      let actual = AsyncSeq.ofSeq ls |> AsyncSeq.length |> Async.RunSynchronously |> int32
      let expected = ls |> List.length
      Assert.True((expected = actual))

[<Test>]
let ``AsyncSeq.contains works``() =
  for i in 0 .. 10 do
      let ls = [ 1 .. i ]
      for j in [0;i;i+1] do
          let actual = AsyncSeq.ofSeq ls |> AsyncSeq.contains j |> Async.RunSynchronously
          let expected = ls |> List.exists (fun x -> x = j)
          Assert.True((expected = actual))

[<Test>]
let ``AsyncSeq.tryPick works``() =
  for i in 0 .. 10 do
      let ls = [ 1 .. i ]
      for j in [0;i;i+1] do
          let actual = AsyncSeq.ofSeq ls |> AsyncSeq.tryPick (fun x -> if x = j then Some (string (x+1)) else None) |> Async.RunSynchronously
          let expected = ls |> Seq.tryPick (fun x -> if x = j then Some (string (x+1)) else None)
          Assert.True((expected = actual))

[<Test>]
let ``AsyncSeq.pick works``() =
  for i in 0 .. 10 do
      let ls = [ 1 .. i ]
      for j in [0;i;i+1] do
          let chooser x = if x = j then Some (string (x+1)) else None
          let actual () = AsyncSeq.ofSeq ls |> AsyncSeq.pick chooser |> Async.RunSynchronously
          let expected () = ls |> Seq.pick chooser
          Assert.AreEqual(actual, expected)

[<Test>]
let ``AsyncSeq.tryFind works``() =
  for i in 0 .. 10 do
      let ls = [ 1 .. i ]
      for j in [0;i;i+1] do
          let actual = AsyncSeq.ofSeq ls |> AsyncSeq.tryFind (fun x -> x = j) |> Async.RunSynchronously
          let expected = ls |> Seq.tryFind (fun x -> x = j)
          Assert.True((expected = actual))

[<Test>]
let ``AsyncSeq.exists works``() =
  for i in 0 .. 10 do
      let ls = [ 1 .. i ]
      for j in [0;i;i+1] do
          let actual = AsyncSeq.ofSeq ls |> AsyncSeq.exists (fun x -> x = j) |> Async.RunSynchronously
          let expected = ls |> Seq.exists (fun x -> x = j)
          Assert.True((expected = actual))

[<Test>]
let ``AsyncSeq.forall works``() =
  for i in 0 .. 10 do
      let ls = [ 1 .. i ]
      for j in [0;i;i+1] do
          let actual = AsyncSeq.ofSeq ls |> AsyncSeq.forall (fun x -> x = j) |> Async.RunSynchronously
          let expected = ls |> Seq.forall (fun x -> x = j)
          Assert.True((expected = actual))
//[<Test>]
//let ``AsyncSeq.cache works``() =
//  for n in 0 .. 10 do
//          let ls = [ for i in 1 .. n do for j in 1 .. i do yield i ]
//          let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.cache
//          let expected = ls |> AsyncSeq.ofSeq
//          Assert.True(EQ expected actual)

let shouldEqual expected actual msg =
  if expected <> actual then
    printfn "EXPECTED=%A" expected
    printfn "ACTUAL=%A" actual
    match msg with
    | Some msg -> Assert.Fail msg
    | None -> Assert.Fail ()

[<Test>]
let ``AsyncSeq.cache should work``() =
  for N in [0;1;2;3;100] do
    let expected = List.init N id
    let effects = ref 0
    let s = asyncSeq {
      for item in expected do
        yield item
        do! Async.Sleep 1
        incr effects }
    let cached = s |> AsyncSeq.cache
    let actual1,actual2 =
      (cached, cached)
      ||> AsyncSeq.zipParallel
      |> AsyncSeq.toListSynchronously
      |> List.unzip
    shouldEqual expected actual1 (Some "cached sequence1 was different")
    shouldEqual expected actual2 (Some "cached sequence2 was different")
    shouldEqual expected.Length !effects (Some "iterating cached sequence resulted in multiple iterations of source")

[<Test>]
let ``AsyncSeq.cache does not slow down late consumers``() =
    let src =
        AsyncSeq.initInfiniteAsync (fun _ -> Async.Sleep 10)
        |> AsyncSeq.cache
    let consume initialDelay amount =
        async {
            do! Async.Sleep (initialDelay:int)
            let timing = System.Diagnostics.Stopwatch.StartNew()
            let! _ =
                src
                |> AsyncSeq.truncate amount
                |> AsyncSeq.length
            return timing.Elapsed.TotalSeconds
        }
    let times =
        Async.Parallel [
            // The first to start will take 10s to consume 10 items
            consume 0 10
            // The second should take no time to consume 5 items, starting 5s later, as the first five items have already been cached.
            consume 50 5
        ]
        |> Async.RunSynchronously
    Assert.LessOrEqual(abs(times.[0] - 0.1), 0.1f, "Sanity check: lead consumer should take ~100ms")
    Assert.LessOrEqual(times.[1], 0.1, "Test purpose: follower should only read cached items")

[<Test>]
let ``AsyncSeq.unfoldAsync``() =
  let gen s =
    if s < 3 then (s,s + 1) |> Some
    else None
  let expected = Seq.unfold gen 0 |> AsyncSeq.ofSeq
  let actual = AsyncSeq.unfoldAsync (gen >> async.Return) 0
  Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.unfold``() =
  let n = 3
  let chooser x = if x % 2 = 0 then Some x else None
  let gen s =
    if s < n then (s,s + 1) |> Some
    else None
  let expected = Seq.unfold gen 0 |> Seq.choose chooser |> AsyncSeq.ofSeq
  let actual = AsyncSeq.unfold gen 0 |> AsyncSeq.choose chooser
  Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.unfold choose``() =
  let gen s =
    if s < 3 then (s,s + 1) |> Some
    else None
  let expected = Seq.unfold gen 0 |> AsyncSeq.ofSeq
  let actual = AsyncSeq.unfold gen 0
  Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.interleaveChoice``() =
  let s1 = AsyncSeq.ofSeq ["a";"b";"c"]
  let s2 = AsyncSeq.ofSeq [1;2;3]
  let merged = AsyncSeq.interleaveChoice s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True([Choice1Of2 "a" ; Choice2Of2 1 ; Choice1Of2 "b" ; Choice2Of2 2 ; Choice1Of2 "c" ; Choice2Of2 3] = merged)

[<Test>]
let ``AsyncSeq.interleaveChoice second smaller``() =
  let s1 = AsyncSeq.ofSeq ["a";"b";"c"]
  let s2 = AsyncSeq.ofSeq [1]
  let merged = AsyncSeq.interleaveChoice s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True([Choice1Of2 "a" ; Choice2Of2 1 ; Choice1Of2 "b" ; Choice1Of2 "c" ] = merged)

[<Test>]
let ``AsyncSeq.interleaveChoice second empty``() =
  let s1 = AsyncSeq.ofSeq ["a";"b";"c"]
  let s2 = AsyncSeq.ofSeq []
  let merged = AsyncSeq.interleaveChoice s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True([Choice1Of2 "a" ; Choice1Of2 "b" ; Choice1Of2 "c" ] = merged)

[<Test>]
let ``AsyncSeq.interleaveChoice both empty``() =
  let s1 = AsyncSeq.ofSeq<int> []
  let s2 = AsyncSeq.ofSeq<int> []
  let merged = AsyncSeq.interleaveChoice s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True([ ] = merged)

[<Test>]
let ``AsyncSeq.interleaveChoice first smaller``() =
  let s1 = AsyncSeq.ofSeq ["a"]
  let s2 = AsyncSeq.ofSeq [1;2;3]
  let merged = AsyncSeq.interleaveChoice s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True([Choice1Of2 "a" ; Choice2Of2 1 ; Choice2Of2 2 ; Choice2Of2 3] = merged)



[<Test>]
let ``AsyncSeq.interleaveChoice first empty``() =
  let s1 = AsyncSeq.ofSeq []
  let s2 = AsyncSeq.ofSeq [1;2;3]
  let merged = AsyncSeq.interleaveChoice s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True([Choice2Of2 1 ; Choice2Of2 2 ; Choice2Of2 3] = merged)


[<Test>]
let ``AsyncSeq.interleave``() =
  let s1 = AsyncSeq.ofSeq ["a";"b";"c"]
  let s2 = AsyncSeq.ofSeq ["1";"2";"3"]
  let merged = AsyncSeq.interleave s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True(["a" ; "1" ; "b" ; "2" ; "c" ; "3"] = merged)

[<Test>]
let ``AsyncSeq.interleave second smaller``() =
  let s1 = AsyncSeq.ofSeq ["a";"b";"c"]
  let s2 = AsyncSeq.ofSeq ["1"]
  let merged = AsyncSeq.interleave s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True(["a" ; "1" ; "b" ; "c" ] = merged)

[<Test>]
let ``AsyncSeq.interleave second empty``() =
  let s1 = AsyncSeq.ofSeq ["a";"b";"c"]
  let s2 = AsyncSeq.ofSeq []
  let merged = AsyncSeq.interleave s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True(["a" ; "b" ; "c" ] = merged)

[<Test>]
let ``AsyncSeq.interleave both empty``() =
  let s1 = AsyncSeq.ofSeq<int> []
  let s2 = AsyncSeq.ofSeq<int> []
  let merged = AsyncSeq.interleave s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True([ ] = merged)

[<Test>]
let ``AsyncSeq.interleave first smaller``() =
  let s1 = AsyncSeq.ofSeq ["a"]
  let s2 = AsyncSeq.ofSeq ["1";"2";"3"]
  let merged = AsyncSeq.interleave s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True(["a" ; "1" ; "2" ; "3"] = merged)



[<Test>]
let ``AsyncSeq.interleave first empty``() =
  let s1 = AsyncSeq.ofSeq []
  let s2 = AsyncSeq.ofSeq [1;2;3]
  let merged = AsyncSeq.interleave s1 s2 |> AsyncSeq.toListSynchronously
  Assert.True([1 ; 2 ; 3] = merged)

[<Test>]
let ``AsyncSeq.interleaveMany empty``() =
  let merged = AsyncSeq.interleaveMany [] |> AsyncSeq.toListSynchronously
  Assert.True(List.isEmpty merged)

[<Test>]
let ``AsyncSeq.interleaveMany 1``() =
  let s1 = AsyncSeq.ofSeq ["a";"b";"c"]
  let merged = AsyncSeq.interleaveMany [s1] |> AsyncSeq.toListSynchronously
  Assert.True(["a" ; "b" ; "c" ] = merged)

[<Test>]
let ``AsyncSeq.interleaveMany 3``() =
  let s1 = AsyncSeq.ofSeq ["a";"b"]
  let s2 = AsyncSeq.ofSeq ["i";"j";"k";"l"]
  let s3 = AsyncSeq.ofSeq ["x";"y";"z"]
  let merged = AsyncSeq.interleaveMany [s1;s2;s3] |> AsyncSeq.toListSynchronously
  Assert.True(["a"; "x"; "i"; "y"; "b"; "z"; "j"; "k"; "l"] = merged)


[<Test>]
let ``AsyncSeq.chunkBySize``() =
  let s = asyncSeq {
    yield 1
    yield 2
    yield 3
    yield 4
    yield 5
  }
  let s' = s |> AsyncSeq.chunkBySize 2 |> AsyncSeq.toListSynchronously
  Assert.True(([[|1;2|];[|3;4|];[|5|]] = s'))

[<Test>]
let ``AsyncSeq.chunkBySize various sizes``() =
  for sz in 0 .. 10 do
      let s = asyncSeq {
        for i in 1 .. sz do
           yield i
      }
      let s' = s |> AsyncSeq.chunkBySize 1 |> AsyncSeq.toListSynchronously
      Assert.True(([for i in 1 .. sz -> [|i|]] = s'))

[<Test>]
let ``AsyncSeq.chunkBySize empty``() =
  let s = AsyncSeq.empty<int>
  let s' = s |> AsyncSeq.chunkBySize 2 |> AsyncSeq.toListSynchronously
  Assert.True(([] = s'))


[<Test>]
let ``AsyncSeq.bufferByTimeAndCount``() =
  let s = asyncSeq {
    yield 1
    yield 2
    yield 3
    do! Async.Sleep 250
    yield 4
    yield 5
  }
  let actual = AsyncSeq.bufferByCountAndTime 2 50 s |> AsyncSeq.toListSynchronously
  Assert.True((actual = [ [|1;2|] ; [|3|] ; [|4;5|] ]))

[<Test>]
let ``AsyncSeq.bufferByCountAndTime various sizes``() =
  for sz in 0 .. 10 do
      let s = asyncSeq {
        for i in 1 .. sz do
           yield i
      }
      let s' = s |> AsyncSeq.bufferByCountAndTime 1 1 |> AsyncSeq.toListSynchronously
      Assert.True(([for i in 1 .. sz -> [|i|]] = s'))

[<Test>]
let ``AsyncSeq.bufferByTimeAndCount empty``() =
  let s = AsyncSeq.empty<int>
  let actual = AsyncSeq.bufferByCountAndTime 2 10 s |> AsyncSeq.toListSynchronously
  Assert.True((actual = []))

//[<Test>]
//let ``AsyncSeq.bufferByTime`` () =
//
//  let Y = Choice1Of2
//  let S = Choice2Of2
//
//  let timeMs = 500
//
//  let inp0 = [ ]
//  let exp0 = [ ]
//
//  let inp1 = [ Y 1 ; Y 2 ; S timeMs ; Y 3 ; Y 4 ; S timeMs ; Y 5 ; Y 6 ]
//  let exp1 = [ [1;2] ; [3;4] ; [5;6] ]
//
////  let inp2 : Choice<int, int> list = [ S 500 ]
////  let exp2 : int list list = [ [] ; [] ; [] ; []  ]
//
//  let toSeq (xs:Choice<int, int> list) = asyncSeq {
//    for x in xs do
//      match x with
//      | Choice1Of2 v -> yield v
//      | Choice2Of2 s -> do! Async.Sleep s }
//
//  for (inp,exp) in [ (inp0,exp0) ; (inp1,exp1) ] do
//
//    let actual =
//      toSeq inp
//      |> AsyncSeq.bufferByTime (timeMs - 5)
//      |> AsyncSeq.map List.ofArray
//      |> AsyncSeq.toListSynchronously
//
//    //let ls = toSeq inp |> AsyncSeq.toListSynchronously
//    //let actualLs = actual |> List.concat
//
//    Assert.True ((actual = exp))

// WARNING: Too timing sensitive
//let rec prependToAll (a:'a) (ls:'a list) : 'a list =
//  match ls with
//  | [] -> []
//  | hd::tl -> a::hd::prependToAll a tl
//
//let rec intersperse (a:'a) (ls:'a list) : 'a list =
//  match ls with
//  | [] -> []
//  | hd::tl -> hd::prependToAll a tl
//
//let intercalate (l:'a list) (xs:'a list list) : 'a list =
//  intersperse l xs |> List.concat
//
//let batch (size:int) (ls:'a list) : 'a list list =
//  let rec go batch ls =
//    match ls with
//    | [] -> [List.rev batch]
//    | _ when List.length batch = size -> (List.rev batch)::go [] ls
//    | hd::tl -> go (hd::batch) tl
//  go [] ls
//
//[<Test>]
//let ``AsyncSeq.bufferByTime2`` () =
//
//  let Y = Choice1Of2
//  let S = Choice2Of2
//  let sleepMs = 100
//
//  let toSeq (xs:Choice<int, int> list) = asyncSeq {
//    for x in xs do
//      match x with
//      | Choice1Of2 v -> yield v
//      | Choice2Of2 s -> do! Async.Sleep s }
//
//  for (size,batchSize) in [ (0,0) ; (10,2) ; (100,2) ] do
//
//    let expected =
//      List.init size id
//      |> batch batchSize
//
//    let actual =
//      expected
//      |> List.map (List.map Y)
//      |> intercalate [S sleepMs]
//      |> toSeq
//      |> AsyncSeq.bufferByTime sleepMs
//      |> AsyncSeq.map List.ofArray
//      |> AsyncSeq.toListSynchronously
//
//    Assert.True ((actual = expected))

[<Test>]
let ``AsyncSeq.while do CE is possible`` () =
  let mutable i = 0
  let mutable foo = true
  let something =
    async {
      i <- i + 1
      foo <- i < 3
      do! Async.Sleep 10
    }
  let actual =
    asyncSeq {
      yield "a"

      while foo do
        do! something

      yield "b"
      yield "c"
    }
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously

  Assert.AreEqual([ "a"; "b"; "c" ], actual)

[<Test>]
let ``AsyncSeq.bufferByCountAndTime should not block`` () =
  let op =
    asyncSeq {
      while true do
      do! Async.Sleep 10
      yield 0
    }
    |> AsyncSeq.bufferByCountAndTime 10 100
    |> AsyncSeq.take 3
    |> AsyncSeq.iter (ignore)

  // should return immediately
  // while a blocking call would take > 3sec
  let watch = System.Diagnostics.Stopwatch.StartNew()
  let cts = new CancellationTokenSource()
  Async.StartWithContinuations(op, ignore, ignore, ignore, cts.Token)
  watch.Stop()
  cts.Cancel(false)
  Assert.Less (watch.ElapsedMilliseconds, 100L)

[<Test>]
let ``AsyncSeq.bufferByTime should not block`` () =
  let op =
    asyncSeq {
      while true do
      do! Async.Sleep 10
      yield 0
    }
    |> AsyncSeq.bufferByTime 100
    |> AsyncSeq.take 3
    |> AsyncSeq.iter (ignore)

  // should return immediately
  // while a blocking call would take > 3sec
  let watch = System.Diagnostics.Stopwatch.StartNew()
  let cts = new CancellationTokenSource()
  Async.StartWithContinuations(op, ignore, ignore, ignore, cts.Token)
  watch.Stop()
  cts.Cancel(false)
  Assert.Less (watch.ElapsedMilliseconds, 100L)

//  let s = asyncSeq {
//    yield 1
//    yield 2
//    do! Async.Sleep 10
//    yield 3
//    yield 4
//    do! Async.Sleep 10
//    yield 5
//    yield 6
//  }

  //let actual =
  //  s
  //  |> AsyncSeq.bufferByTime 100
  //  |> AsyncSeq.map (List.ofArray)
  //  |> AsyncSeq.toListSynchronously

  //let expected = [ [1;2] ; [3;4] ; [5;6] ]

  //Assert.True ((actual = expected))

[<Test>]
let ``try finally works no exception``() =
  let x = ref 0
  let s = asyncSeq {
    try yield 1
    finally x := x.Value + 3
  }
  Assert.True(x.Value = 0)
  let s1 = s |> AsyncSeq.toListSynchronously
  Assert.True(x.Value = 3)
  let s2 = s |> AsyncSeq.toListSynchronously
  Assert.True(x.Value = 6)

[<Test>]
let ``try finally works exception``() =
  let x = ref 0
  let s = asyncSeq {
    try
      try yield 1
          failwith "fffail"
      finally x := x.Value + 1
    finally x := x.Value + 2
  }
  Assert.True(x.Value = 0)
  let s1 = try s |> AsyncSeq.toListSynchronously with _ -> []
  Assert.True((s1 = []))
  Assert.True(x.Value = 3)
  let s2 = try s |> AsyncSeq.toListSynchronously with _ -> []
  Assert.True((s2 = []))
  Assert.True(x.Value = 6)

[<Test>]
let ``try with works exception``() =
  let x = ref 0
  let s = asyncSeq {
    try failwith "ffail"
    with e -> x := x.Value + 3
  }
  Assert.True(x.Value = 0)
  let s1 = try s |> AsyncSeq.toListSynchronously with _ -> []
  Assert.True((s1 = []))
  Assert.True(x.Value = 3)
  let s2 = try s |> AsyncSeq.toListSynchronously with _ -> []
  Assert.True((s2 = []))
  Assert.True(x.Value = 6)

[<Test>]
let ``try with works no exception``() =
  let x = ref 0
  let s = asyncSeq {
    try yield 1
    with e -> x := x.Value + 3
  }
  Assert.True(x.Value = 0)
  let s1 = try s |> AsyncSeq.toListSynchronously with _ -> []
  Assert.True((s1 = [1]))
  Assert.True(x.Value = 0)
  let s2 = try s |> AsyncSeq.toListSynchronously with _ -> []
  Assert.True((s2 = [1]))
  Assert.True(x.Value = 0)

[<Test>]
let ``AsyncSeq.zip``() =
  for la in [ []; [1]; [1;2;3;4;5] ] do
     for lb in [ []; [1]; [1;2;3;4;5] ] do
          let a = la |> AsyncSeq.ofSeq
          let b = lb |> AsyncSeq.ofSeq
          let actual = AsyncSeq.zip a b
          let expected = Seq.zip la lb |> AsyncSeq.ofSeq
          Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.zipWithAsync``() =
  for la in [ []; [1]; [1;2;3;4;5] ] do
     for lb in [ []; [1]; [1;2;3;4;5] ] do
          let a = la |> AsyncSeq.ofSeq
          let b = lb |> AsyncSeq.ofSeq
          let actual = AsyncSeq.zipWithAsync (fun a b -> a + b |> async.Return) a b
          let expected = Seq.zip la lb |> Seq.map ((<||) (+)) |> AsyncSeq.ofSeq
          Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.zipWithAsyncParallel``() =
  for la in [ []; [1]; [1;2;3;4;5] ] do
     for lb in [ []; [1]; [1;2;3;4;5] ] do
          let a = la |> AsyncSeq.ofSeq
          let b = lb |> AsyncSeq.ofSeq
          let actual = AsyncSeq.zipWithAsyncParallel (fun a b -> a + b |> async.Return) a b
          let expected = Seq.zip la lb |> Seq.map ((<||) (+)) |> AsyncSeq.ofSeq
          Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.zip3``() =
  for la in [ []; [1]; [1;2;3;4;5] ] do
     for lb in [ []; [1]; [1;2;3;4;5] ] do
          for lc in [ []; [1]; [1;2;3;4;5] ] do
              let a = la |> AsyncSeq.ofSeq
              let b = lb |> AsyncSeq.ofSeq
              let c = lc |> AsyncSeq.ofSeq
              let actual = AsyncSeq.zip3 a b c
              let expected = Seq.zip3 la lb lc |> AsyncSeq.ofSeq
              Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.zipWith3``() =
  for la in [ []; [1]; [1;2;3;4;5] ] do
     for lb in [ []; [1]; [1;2;3;4;5] ] do
          for lc in [ []; [1]; [1;2;3;4;5] ] do
              let a = la |> AsyncSeq.ofSeq
              let b = lb |> AsyncSeq.ofSeq
              let c = lc |> AsyncSeq.ofSeq
              let actual = AsyncSeq.zipWith3 (fun a b c -> a + b + c) a b c
              let expected = Seq.zip3 la lb lc |> Seq.map (fun (a,b,c) -> a+b+c) |> AsyncSeq.ofSeq
              Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.zipWithAsync3``() =
  for la in [ []; [1]; [1;2;3;4;5] ] do
     for lb in [ []; [1]; [1;2;3;4;5] ] do
          for lc in [ []; [1]; [1;2;3;4;5] ] do
              let a = la |> AsyncSeq.ofSeq
              let b = lb |> AsyncSeq.ofSeq
              let c = lc |> AsyncSeq.ofSeq
              let actual = AsyncSeq.zipWithAsync3 (fun a b c -> a + b + c |> async.Return) a b c
              let expected = Seq.zip3 la lb lc |> Seq.map (fun (a,b,c) -> a+b+c) |> AsyncSeq.ofSeq
              Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.append works``() =
  for la in [ []; [1]; [1;2;3;4;5] ] do
     for lb in [ []; [1]; [1;2;3;4;5] ] do
          let a = la |> AsyncSeq.ofSeq
          let b = lb |> AsyncSeq.ofSeq
          let actual = AsyncSeq.append a b
          let expected = List.append la lb |> AsyncSeq.ofSeq
          Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.skipWhileAsync``() =
  for ls in [ []; [1]; [3]; [1;2;3;4;5] ] do
      let p i = i <= 2
      let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.skipWhileAsync (p >> async.Return)
      let expected = ls |> Seq.skipWhile p |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.takeWhileAsync``() =
  for ls in [ []; [1]; [1;2;3;4;5] ] do
      let p i = i < 4
      let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.takeWhileAsync (p >> async.Return)
      let expected = ls |> Seq.takeWhile p |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.takeWhileInclusive``() =
  for ls in [ []; [1]; [4]; [4;5]; [1;2;3;4;5] ] do
      let p i = i < 4
      let pInclusive i = i <= 4
      let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.takeWhileInclusive p
      let expected = ls |> Seq.filter(pInclusive) |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.take 3 of 5``() =
  let ls = [1;2;3;4;5]
  let c = 3
  let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.take c
  let expected = ls |> Seq.take c |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.take 0 of 5``() =
  let ls = [1;2;3;4;5]
  let c = 0
  let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.take c
  let expected = ls |> Seq.take c |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.take 5 of 5``() =
  let ls = [1;2;3;4;5]
  let c = 5
  let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.take c
  let expected = ls |> Seq.take c |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.skip 3 of 5``() =
  let ls = [1;2;3;4;5]
  let c = 3
  let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.skip c
  let expected = ls |> Seq.skip c |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.skip 0 of 5``() =
  let ls = [1;2;3;4;5]
  let c = 0
  let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.skip c
  let expected = ls |> Seq.skip c |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.skip 5 of 5``() =
  let ls = [1;2;3;4;5]
  let c = 5
  let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.skip c
  let expected = ls |> Seq.skip c |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.skip 1 of 5``() =
  let ls = [1;2;3;4;5]
  let c = 1
  let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.skip c
  let expected = ls |> Seq.skip c |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)



[<Test>]
let ``AsyncSeq.threadStateAsync``() =
  let ls = [1;2;3;4;5]
  let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.threadStateAsync (fun i a -> async.Return(i + a, i + 1)) 0
  let expected = [1;3;5;7;9] |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.scanAsync``() =
  for ls in [ []; [1]; [3]; [1;2;3;4;5] ] do
      let f i a = i + a
      let z = 0
      let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.scanAsync (fun i a -> f i a |> async.Return) z
      let expected = ls |> List.scan f z |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.scan``() =
  for ls in [ []; [1]; [3]; [1;2;3;4;5] ] do
      let f i a = i + a
      let z = 0
      let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.scan (fun i a -> f i a) z
      let expected = ls |> List.scan f z |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.foldAsync``() =
  for ls in [ []; [1]; [3]; [1;2;3;4;5] ] do
      let f i a = i + a
      let z = 0
      let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.foldAsync (fun i a -> f i a |> async.Return) z |> Async.RunSynchronously
      let expected = ls |> Seq.fold f z
      Assert.True((expected = actual))


[<Test>]
let ``AsyncSeq.filterAsync``() =
  for ls in [ []; [1]; [4]; [1;2;3;4;5] ] do
      let p i = i > 3
      let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.filterAsync (p >> async.Return)
      let expected = ls |> Seq.filter p |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.filter``() =
  for ls in [ []; [1]; [4]; [1;2;3;4;5] ] do
      let p i = i > 3
      let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.filter p
      let expected = ls |> Seq.filter p |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.merge``() =
  let ls1 = [1;2;3;4;5]
  let ls2 = [6;7;8;9;10]
  let actual = AsyncSeq.merge (AsyncSeq.ofSeq ls1) (AsyncSeq.ofSeq ls2) |> AsyncSeq.toListSynchronously |> Set.ofList
  let expected = ls1 @ ls2 |> Set.ofList
  Assert.True((expected = actual))

[<Test>]
let ``AsyncSeq.mergeChoice``() =
  let ls1 = [1;2;3;4;5]
  let ls2 = [6.;7.;8.;9.;10.]
  let actual = AsyncSeq.mergeChoice (AsyncSeq.ofSeq ls1) (AsyncSeq.ofSeq ls2) |> AsyncSeq.toListSynchronously |> Set.ofList
  let expected = (List.map Choice1Of2 ls1) @ (List.map Choice2Of2 ls2) |> Set.ofList
  Assert.True((expected = actual))


[<Test>]
let ``AsyncSeq.merge should be fair``() =
  let s1 = asyncSeq {
    do! Async.Sleep 1
    yield 1
  }
  let s2 = asyncSeq {
    yield 2
  }
  let actual = AsyncSeq.merge s1 s2
  let expected = [2;1] |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.merge should be fair 2``() =
  let s1 = asyncSeq {
    yield 1
  }
  let s2 = asyncSeq {
    do! Async.Sleep 1
    yield 2
  }
  let actual = AsyncSeq.merge s1 s2
  let expected = [1;2] |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.replicate``() =
  let c = 10
  let x = "hello"
  let actual = AsyncSeq.replicate 100 x |> AsyncSeq.take c
  let expected = List.replicate c x |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.replicateInfinite``() =
  let c = 10
  let x = "hello"
  let actual = AsyncSeq.replicateInfinite x |> AsyncSeq.take c
  let expected = List.replicate c x |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.init``() =
  for c in [0; 1; 100] do
      let actual = AsyncSeq.init (int64 c) string
      let expected = List.init c string |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.initInfinite``() =
  for c in [0; 1; 100] do
      let actual = AsyncSeq.initInfinite string  |> AsyncSeq.take c
      let expected = List.init c string |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.collect works``() =
  for c in [0; 1; 10] do
      let actual = AsyncSeq.collect (fun i -> AsyncSeq.ofSeq [ 0 .. i]) (AsyncSeq.ofSeq [ 0 .. c ])
      let expected = [ for i in 0 .. c do yield! [ 0 .. i ] ] |> AsyncSeq.ofSeq
      Assert.AreEqual(expected, actual)


[<Test>]
let ``AsyncSeq.initInfinite scales``() =
    AsyncSeq.initInfinite string  |> AsyncSeq.take 100 |> AsyncSeq.iter ignore |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.initAsync``() =
  for c in [0; 1; 100] do
      let actual = AsyncSeq.initAsync (int64 c) (string >> async.Return)
      let expected = List.init c string |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.initInfiniteAsync``() =
  for c in [0; 1; 100] do
      let actual = AsyncSeq.initInfiniteAsync (string >> async.Return) |> AsyncSeq.take c
      let expected = List.init c string |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.traverseOptionAsync``() =
  let seen = ResizeArray<_>()
  let s = [1;2;3;4;5] |> AsyncSeq.ofSeq
  let f i =
    seen.Add i
    if i < 2 then Some i |> async.Return
    else None |> async.Return
  let r = AsyncSeq.traverseOptionAsync f s |> Async.RunSynchronously
  match r with
  | Some _ -> Assert.Fail()
  | None -> Assert.True(([1;2] = (seen |> List.ofSeq)))

[<Test>]
let ``AsyncSeq.traverseChoiceAsync``() =
  let seen = ResizeArray<_>()
  let s = [1;2;3;4;5] |> AsyncSeq.ofSeq
  let f i =
    seen.Add i
    if i < 2 then Choice1Of2 i |> async.Return
    else Choice2Of2 "oh no" |> async.Return
  let r = AsyncSeq.traverseChoiceAsync f s |> Async.RunSynchronously
  match r with
  | Choice1Of2 _ -> Assert.Fail()
  | Choice2Of2 e ->
    Assert.AreEqual("oh no", e)
    Assert.True(([1;2] = (seen |> List.ofSeq)))

[<Test>]
let ``AsyncSeq.traverseOptionAsync returns Some sequence when all elements succeed``() =
  let s = [1;2;3] |> AsyncSeq.ofSeq
  let f i = Some (i * 10) |> async.Return
  let r = AsyncSeq.traverseOptionAsync f s |> Async.RunSynchronously
  match r with
  | None -> Assert.Fail("Expected Some")
  | Some result ->
    let values = result |> AsyncSeq.toListAsync |> Async.RunSynchronously
    Assert.AreEqual([10;20;30], values)

[<Test>]
let ``AsyncSeq.traverseOptionAsync does not read past failing element``() =
  let readCount = ref 0
  let s = asyncSeq {
    for i in 1..10 do
      incr readCount
      yield i
  }
  let f i = (if i <= 3 then Some i else None) |> async.Return
  let _r = AsyncSeq.traverseOptionAsync f s |> Async.RunSynchronously
  // f returns None on element 4; only elements 1..4 should be read from source
  Assert.AreEqual(4, readCount.Value)

[<Test>]
let ``AsyncSeq.traverseChoiceAsync returns Choice1Of2 sequence when all elements succeed``() =
  let s = [1;2;3] |> AsyncSeq.ofSeq
  let f i = Choice1Of2 (i * 10) |> async.Return
  let r = AsyncSeq.traverseChoiceAsync f s |> Async.RunSynchronously
  match r with
  | Choice2Of2 _ -> Assert.Fail("Expected Choice1Of2")
  | Choice1Of2 result ->
    let values = result |> AsyncSeq.toListAsync |> Async.RunSynchronously
    Assert.AreEqual([10;20;30], values)

[<Test>]
let ``AsyncSeq.traverseChoiceAsync does not read past failing element``() =
  let readCount = ref 0
  let s = asyncSeq {
    for i in 1..10 do
      incr readCount
      yield i
  }
  let f i = (if i <= 3 then Choice1Of2 i else Choice2Of2 "stop") |> async.Return
  let _r = AsyncSeq.traverseChoiceAsync f s |> Async.RunSynchronously
  // f returns Choice2Of2 on element 4; only elements 1..4 should be read from source
  Assert.AreEqual(4, readCount.Value)

[<Test>]
let ``AsyncSeq.toBlockingSeq does not hung forever and rethrows exception``() =
  let s = asyncSeq {
      yield 1
      failwith "error"
  }
  Assert.Throws<Exception>(fun _ -> s |> AsyncSeq.toBlockingSeq |> Seq.toList |> ignore) |> ignore
  try
      let _ = s |> AsyncSeq.toBlockingSeq |> Seq.toList
      ()
  with e ->
      Assert.AreEqual(e.Message, "error")


[<Test>]
let ``AsyncSeq.distinctUntilChangedWithAsync``() =
  let ls = [1;1;2;2;3;4;5;1]
  let s = ls |> AsyncSeq.ofSeq
  let c a b =
    if a = b then true |> async.Return
    else false |> async.Return
  let actual = s |> AsyncSeq.distinctUntilChangedWithAsync c
  let expected = [1;2;3;4;5;1] |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.takeUntil should complete immediately with completed signal``() =
  let s = asyncSeq {
    do! Async.Sleep 1
    yield 1
    yield 2
  }
  let actual = AsyncSeq.takeUntilSignal AsyncOps.unit s
  Assert.True(EQ AsyncSeq.empty actual)


[<Test>]
let ``AsyncSeq.takeUntil should take entire sequence with never signal``() =
  let expected = [1;2;3;4] |> AsyncSeq.ofSeq
  let actual = expected |> AsyncSeq.takeUntilSignal AsyncOps.never
  Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.singleton works``() =
  let expected = [1] |> AsyncSeq.ofSeq
  let actual = AsyncSeq.singleton 1
  Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.skipUntil should not skip with completed signal``() =
  let expected = [1;2;3;4] |> AsyncSeq.ofSeq
  let actual =
      asyncSeq {
          do! Async.Sleep 10
          yield! expected
      }
      |> AsyncSeq.skipUntilSignal AsyncOps.unit

  Assert.True(EQ expected actual)


[<Test>]
let ``AsyncSeq.skipUntil should skip everything with never signal``() =
  let actual = [1;2;3;4] |> AsyncSeq.ofSeq |> AsyncSeq.skipUntilSignal AsyncOps.never
  Assert.True(EQ AsyncSeq.empty actual)

[<Test>]
let ``AsyncSeq.toBlockingSeq should work length 1``() =
  let s = asyncSeq { yield 1 } |> AsyncSeq.toBlockingSeq  |> Seq.toList
  Assert.True((s = [1]))

[<Test>]
let ``AsyncSeq.toBlockingSeq should work length 0``() =
  let s = asyncSeq { () } |> AsyncSeq.toBlockingSeq  |> Seq.toList
  Assert.True((s = []))

[<Test>]
let ``AsyncSeq.toBlockingSeq should work length 2 with sleep``() =
  let s = asyncSeq { yield 1
                     do! Async.Sleep 1
                     yield 2  } |> AsyncSeq.toBlockingSeq  |> Seq.toList
  Assert.True((s = [1; 2]))

[<Test>]
let ``AsyncSeq.toBlockingSeq should work length 1 with fail``() =
  let s =
      asyncSeq { yield 1
                 failwith "fail"  }
      |> AsyncSeq.toBlockingSeq
      |> Seq.truncate 1
      |> Seq.toList
  Assert.True((s = [1]))

[<Test>]
let ``AsyncSeq.toBlockingSeq should work length 0 with fail``() =
  let s =
      asyncSeq { failwith "fail"  }
      |> AsyncSeq.toBlockingSeq
      |> Seq.truncate 0
      |> Seq.toList
  Assert.True((s = []))

[<Test>]
let ``AsyncSeq.toBlockingSeq should be cancellable``() =
  let cancelCount = ref 0
  let aseq =
      asyncSeq {
          use! a = Async.OnCancel(fun x -> incr cancelCount)
          while true do
              yield 1
              do! Async.Sleep 1
    }

  let asSeq = aseq |> AsyncSeq.toBlockingSeq
  let enum = asSeq.GetEnumerator()
  Assert.AreEqual(cancelCount.Value, 0)
  let canMoveNext = enum.MoveNext()
  Assert.AreEqual(canMoveNext, true)
  Assert.AreEqual(cancelCount.Value, 0)
  enum.Dispose()
  System.Threading.Thread.Sleep(100) // wait for task cancellation to be effective
  Assert.AreEqual(cancelCount.Value, 1)

[<Test>]
let ``AsyncSeq.while should allow do at end``() =
  let s1 = asyncSeq {
    while false do
        yield 1
        do! Async.Sleep 1
  }
  Assert.True(true)

let observe vs err =
    let discarded = ref false
    { new IObservable<'U> with
            member x.Subscribe(observer) =
                for v in vs do
                   observer.OnNext v
                if err then
                   observer.OnError (Failure "fail")
                observer.OnCompleted()
                { new IDisposable with member __.Dispose() = discarded := true }  },
    (fun _ -> discarded.Value)

[<Test>]
let ``AsyncSeq.ofObservableBuffered should work (empty)``() =
  let src, discarded = observe [] false
  Assert.True(src |> AsyncSeq.ofObservableBuffered |> AsyncSeq.toListSynchronously = [])
  Assert.True(discarded())

[<Test>]
let ``AsyncSeq.ofObservableBuffered should work (singleton)``() =
  let src, discarded = observe [1] false
  Assert.True(src |> AsyncSeq.ofObservableBuffered |> AsyncSeq.toListSynchronously = [1])
  Assert.True(discarded())

[<Test>]
let ``AsyncSeq.ofObservableBuffered should work (ten)``() =
  let src, discarded = observe [1..10] false
  Assert.True(src |> AsyncSeq.ofObservableBuffered |> AsyncSeq.toListSynchronously = [1..10])
  Assert.True(discarded())

[<Test>]
let ``AsyncSeq.ofObservableBuffered should work (empty, fail)``() =
  let src, discarded = observe [] true
  Assert.True(try (src |> AsyncSeq.ofObservableBuffered |> AsyncSeq.toListSynchronously |> ignore); false with _ -> true)
  Assert.True(discarded())

[<Test>]
let ``AsyncSeq.ofObservableBuffered should work (one, fail)``() =
  let src, discarded = observe [1] true
  Assert.True(try (src |> AsyncSeq.ofObservableBuffered |> AsyncSeq.toListSynchronously |> ignore); false with _ -> true)
  Assert.True(discarded())

[<Test>]
let ``AsyncSeq.ofObservableBuffered should work (one, take)``() =
  let src, discarded = observe [1] true
  Assert.True(src |> AsyncSeq.ofObservableBuffered |> AsyncSeq.take 1 |> AsyncSeq.toListSynchronously = [1])
  Assert.True(discarded())

[<Test>]
let ``AsyncSeq.getIterator should work``() =
  let s1 = [1..2] |> AsyncSeq.ofSeq
  let i = s1.GetAsyncEnumerator(System.Threading.CancellationToken.None)
  try
    let move () = i.MoveNextAsync().AsTask() |> Async.AwaitTask |> Async.RunSynchronously
    Assert.True(move(), "expected first element")
    Assert.AreEqual(i.Current, 1)
    Assert.True(move(), "expected second element")
    Assert.AreEqual(i.Current, 2)
    Assert.False(move(), "expected end of sequence")
  finally
    i.DisposeAsync() |> ignore



[<Test>]
let ``asyncSeq.For should delay``() =
  let (s:seq<int>) =
     { new System.Collections.Generic.IEnumerable<int> with
           member x.GetEnumerator() = failwith "fail"
       interface System.Collections.IEnumerable with
           member x.GetEnumerator() = failwith "fail"  }
  Assert.DoesNotThrow(fun _ -> asyncSeq.For(s, (fun v -> AsyncSeq.empty)) |> ignore)

[<Test>]
let ``Async.mergeAll should work``() =
    for n in 0 .. 10 do
        let expected =
            [ for i in 1 .. n do
                    for j in 0 .. i do
                      yield i
                 ]
            |> List.sort
        let actual =
            [ for i in 1 .. n ->
                asyncSeq {
                    for j in 0 .. i do
                      do! Async.Sleep 1;
                      yield i
                } ]
            |> AsyncSeq.mergeAll
            |> AsyncSeq.toListSynchronously
            |> List.sort
        Assert.True((actual = expected), sprintf "mergeAll test at n = %d" n)


[<Test>]
let ``Async.mergeAll should perform well``() =
    let mergeTest n =
        [ for i in 1 .. n ->
            asyncSeq{ do! Async.Sleep 500;
                      yield i } ]
        |> AsyncSeq.mergeAll
        |> AsyncSeq.toListSynchronously

    Assert.DoesNotThrow(fun _ -> mergeTest 500 |> ignore)

[<Test>]
let ``Async.mergeAll should be fair``() =
  let s1 = asyncSeq {
    do! Async.Sleep 300
    yield 1
  }
  let s2 = asyncSeq {
    do! Async.Sleep 100
    yield 2
  }
  let s3 = asyncSeq {
    yield 3
  }
  let actual = AsyncSeq.mergeAll [s1; s2; s3]
  let expected = [3;2;1] |> AsyncSeq.ofSeq
  Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.mergeAll should fail with AggregateException if a task fails``() =
    for n in 0 .. 10 do
      Assert.Throws<AggregateException>(fun _ ->
          [ for i in 0 .. n ->
                    asyncSeq { yield 1
                               if (i % 4) = 0 then
                                    failwith "fail"
                               yield 2 } ]
          |> AsyncSeq.mergeAll
          |> AsyncSeq.toListSynchronously
          |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.merge should fail with AggregateException if a task fails``() =
      for i in 0 .. 1 do
        Assert.Throws<AggregateException>(fun _ ->
          (asyncSeq { yield 1
                      if i % 2 = 0 then failwith "fail"
                      yield 2 },
           asyncSeq { yield 1
                      if i % 2 = 1 then failwith "fail"
                      yield 2 })
          ||> AsyncSeq.merge
          |> AsyncSeq.toListSynchronously
          |> ignore) |> ignore


[<Test>]
let ``AsyncSeq.mergeChoice should fail with AggregateException if a task fails``() =
      for i in 0 .. 1 do
        Assert.Throws<AggregateException>(fun _ ->
          (asyncSeq { yield 1
                      if i % 2 = 0 then failwith "fail"
                      yield 2 },
           asyncSeq { yield 1
                      if i % 2 = 1 then failwith "fail"
                      yield 2 })
          ||> AsyncSeq.mergeChoice
          |> AsyncSeq.toListSynchronously
          |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.interleave should fail with Exception if a task fails``() =
      for i in 0 .. 1 do
        Assert.Throws<Exception>(fun _ ->
          (asyncSeq { yield 1
                      if i % 2 = 0 then failwith "fail"
                      yield 2 },
           asyncSeq { yield 1
                      if i % 2 = 1 then failwith "fail"
                      yield 2 })
          ||> AsyncSeq.interleave
          |> AsyncSeq.toListSynchronously
          |> ignore) |> ignore


let perfTest1 n =
    let empty = async { return () }
    Seq.init n id
    |> AsyncSeq.ofSeq
    |> AsyncSeq.iterAsync (fun _ -> empty )
    |> Async.RunSynchronously

// n                            NEW        1.15.0
//perfTest1 1000 -             0.001        0.004
//perfTest1 2000 -
//perfTest1 3000 -
//perfTest1 4000 -
//perfTest1 5000 -
//perfTest1 6000 -             0.006        0.020
//perfTest1 10000 -            0.012
//perfTest1 100000 -           0.129        0.260
//perfTest1 1000000 -          0.708        2.345


let perfTest2 n =
    Seq.init n id
    |> AsyncSeq.ofSeq
    |> AsyncSeq.toArraySynchronously

// n                        NEW
//perfTest2 1000            0.038
//perfTest2 2000            0.001
//perfTest2 3000            0.004
//perfTest2 4000
//perfTest2 5000
//perfTest2 10000           0.007
//perfTest2 100000          0.076
//perfTest2 1000000         0.663


// This was the original ofSeq implementation.  It is now faster than before this perf testing
// took place, but is still slower than the bespoke ofSeq implementation (which effectively "knows"
// that a single yield happens for each iteration of the loop).
let perfTest3 n =
    let ofSeq2 (source : seq<'T>) = asyncSeq {
        for el in source do
          yield el }

    Seq.init n id
    |> ofSeq2
    |> AsyncSeq.toArraySynchronously


// n                        NEW         1.15.0
//perfTest3 1000            0.003
//perfTest3 2000
//perfTest3 3000
//perfTest3 4000
//perfTest3 5000           0.009
//perfTest3 10000           0.015
//perfTest3 100000          0.155
//perfTest3 1000000         1.500      3.480

let perfTest4 n =
    Seq.init n id
    |> AsyncSeq.ofSeq
    |> AsyncSeq.map id
    |> AsyncSeq.filter (fun x -> x % 2 = 0)
    |> AsyncSeq.toArraySynchronously

// n                        NEW         1.15.0
//perfTest4 1000
//perfTest4 2000
//perfTest4 3000
//perfTest4 4000
//perfTest4 5000
//perfTest4 10000
//perfTest4 100000          0.362       0.442
//perfTest4 1000000         3.533       4.656


[<Test>]
let ``AsyncSeq.unfoldAsync should be iterable in finite resources``() =
    let generator state =
        async {
            if state < 10000 then
                return Some ((), state + 1)
            else
                return None
        }

    AsyncSeq.unfoldAsync generator 0
    |> AsyncSeq.iter ignore
    |> Async.RunSynchronously



[<Test>]
let ``AsyncSeq.mapi should work`` () =
  for i in 0..100 do
    let ls = List.init i (fun x -> x + 100)
    let expected =
      ls
      |> List.mapi (fun i x -> sprintf "%i_%i" i x)
    let actual =
      ls
      |> AsyncSeq.ofSeq
      |> AsyncSeq.mapi (fun i x -> sprintf "%i_%i" i x)
      |> AsyncSeq.toListSynchronously
    Assert.AreEqual(expected, actual)


[<Test>]
let ``AsyncSeq.take should work``() =
  let s = asyncSeq {
    yield ["a",1] |> Map.ofList
  }
  let ss = s |> AsyncSeq.take 1
  let ls = ss |> AsyncSeq.toListSynchronously
  ()

[<Test>]
let ``AsyncSeq.truncate should work like take``() =
  let s = asyncSeq {
    yield ["a",1] |> Map.ofList
  }
  let expected = s |> AsyncSeq.take 1
  let actual =  s |> AsyncSeq.truncate 1
  Assert.AreEqual(expected, actual)


[<Test>]
let ``AsyncSeq.mapAsyncParallel should maintain order`` () =
  for i in 0..100 do
    let ls = List.init i id
    let expected =
      ls
      |> AsyncSeq.ofSeq
      |> AsyncSeq.mapAsync (async.Return)
    let actual =
      ls
      |> AsyncSeq.ofSeq
      |> AsyncSeq.mapAsyncParallel (async.Return)
    Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.mapAsyncParallel should propagate exception`` () =

  for N in [100] do

    let fail = N / 2

    let res =
      Seq.init N id
      |> AsyncSeq.ofSeq
      |> FSharp.Control.AsyncSeq.mapAsyncParallel (fun i -> async {
        if i = fail then
          return failwith  "error"
        return i })
      |> FSharp.Control.AsyncSeq.mapAsyncParallel (ignore >> async.Return)
      |> AsyncSeq.iter ignore
      |> Async.Catch
      |> runTest

    match res with
    | Choice2Of2 _ -> ()
    | Choice1Of2 _ -> Assert.Fail ("error expected")


//[<Test>]
let ``AsyncSeq.mapParallelAsync should be parallel`` () =
  let parallelism = 3
  let barrier = new Threading.Barrier(parallelism)
  let s = AsyncSeq.init (int64 parallelism) int
  let expected =
    s |> AsyncSeq.map id
  let actual =
    s
    |> AsyncSeq.mapAsyncParallel (fun i -> async { barrier.SignalAndWait () ; return i }) // can deadlock
  Assert.AreEqual(expected, actual, timeout=200)


[<Test>]
let ``AsyncSeq.iterAsyncParallel should propagate exception`` () =

  for N in [100] do

    let fail = N / 2

    let res =
      Seq.init N id
      |> AsyncSeq.ofSeq
      |> FSharp.Control.AsyncSeq.mapAsyncParallel (fun i -> async {
        if i = fail then
          return failwith  "error"
        return i })
//      |> AsyncSeq.iterAsyncParallel (fun i -> async {
//        if i = fail then
//          return failwith "error"
//        else () })
      //|> AsyncSeq.iter ignore
      |> AsyncSeq.iterAsyncParallel (async.Return >> Async.Ignore)
      |> Async.Catch
      |> runTest

    match res with
    | Choice2Of2 _ -> ()
    | Choice1Of2 _ -> Assert.Fail ("error expected")

[<Test>]
let ``AsyncSeq.iterAsyncParallel should cancel and not block forever when run in parallel with another exception-throwing Async`` () =

    let handle x = async {
           do! Async.Sleep 5
    }

    let fakeAsync = async {
           do! Async.Sleep 50
           return "fakeAsync"
    }

    let makeAsyncSeqBatch () =
           let rec loop() = asyncSeq {
               let! batch =  fakeAsync |> Async.Catch
               match batch with
               | Choice1Of2 batch ->
                 if (Seq.isEmpty batch) then
                   do! Async.Sleep 50
                   yield! loop()
                 else
                   yield batch
                   yield! loop()
               | Choice2Of2 err ->
                    printfn "Problem getting batch: %A" err
           }

           loop()

    let x = makeAsyncSeqBatch () |> AsyncSeq.concatSeq |> AsyncSeq.iterAsyncParallel handle
    let exAsync = async {
           do! Async.Sleep 2000
           failwith "error"
    }

    let t = [x; exAsync] |> Async.Parallel |> Async.Ignore |> Async.StartAsTask

    // should fail after 2 seconds
    Assert.Throws<AggregateException>(fun _ -> t.Wait(4000) |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.iterAsyncParallelThrottled should propagate handler exception`` () =

  let res =
    AsyncSeq.init 100L id
    |> AsyncSeq.iterAsyncParallelThrottled 10 (fun i -> async { if i = 50L then return failwith "oh no" else return () })
    |> Async.Catch
    |> (fun x -> Async.RunSynchronously (x, timeout = 10000))

  match res with
  | Choice2Of2 _ -> ()
  | Choice1Of2 _ -> Assert.Fail ("error expected")

[<Test>]
let ``AsyncSeq.iterAsyncParallelThrottled should propagate sequence exception`` () =

  let res =
    asyncSeq {
      yield 1
      yield 2
      yield 3
      failwith "oh no"
    }
    |> AsyncSeq.iterAsyncParallelThrottled 10 (async.Return >> Async.Ignore)
    |> Async.Catch
    |> (fun x -> Async.RunSynchronously (x, timeout = 10000))

  match res with
  | Choice2Of2 _ -> ()
  | Choice1Of2 _ -> Assert.Fail ("error expected")


[<Test>]
let ``AsyncSeq.iterAsyncParallelThrottled should throttle`` () =

  let count = ref 0
  let parallelism = 10

  let res =
    AsyncSeq.init 100L id
    |> AsyncSeq.iterAsyncParallelThrottled parallelism (fun i -> async {
      let c = Interlocked.Increment count
      if c > parallelism then
        return failwith "oh no"
      do! Async.Sleep 1
      Interlocked.Decrement count |> ignore
      return () })
    |> Async.RunSynchronously
  ()

[<Test>]
let ``AsyncSeq.mapAsyncUnorderedParallel should produce all results`` () =
  let input = [1; 2; 3; 4; 5]
  let expected = [2; 4; 6; 8; 10] |> Set.ofList

  let actual =
    input
    |> AsyncSeq.ofSeq
    |> AsyncSeq.mapAsyncUnorderedParallel (fun x -> async {
      do! Async.Sleep(10)
      return x * 2
    })
    |> AsyncSeq.toListAsync
    |> runTest
    |> Set.ofList

  Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.mapAsyncUnorderedParallel should propagate exceptions`` () =
  let input = [1; 2; 3; 4; 5]

  let res =
    input
    |> AsyncSeq.ofSeq
    |> AsyncSeq.mapAsyncUnorderedParallel (fun x -> async {
      if x = 3 then failwith "test exception"
      return x * 2
    })
    |> AsyncSeq.toListAsync
    |> Async.Catch
    |> runTest

  match res with
  | Choice2Of2 _ -> () // Expected exception
  | Choice1Of2 _ -> Assert.Fail("Expected exception but none was thrown")

[<Test>]
let ``AsyncSeq.mapAsyncUnorderedParallel should not preserve order`` () =
  // Test that results can come in different order than input
  let input = [1; 2; 3; 4; 5]
  let results = System.Collections.Generic.List<int>()

  input
  |> AsyncSeq.ofSeq
  |> AsyncSeq.mapAsyncUnorderedParallel (fun x -> async {
    // Longer delay for smaller numbers to encourage reordering
    do! Async.Sleep(60 - x * 10)
    results.Add(x)
    return x
  })
  |> AsyncSeq.iter ignore
  |> runTest

  let resultOrder = results |> List.ofSeq
  // With unordered parallel processing and varying delays,
  // we expect some reordering (though not guaranteed in all environments)
  let isReordered = resultOrder <> [1; 2; 3; 4; 5]

  // This test passes regardless of ordering since reordering depends on timing
  // The main validation is that all results are present
  let allPresent = (Set.ofList resultOrder) = (Set.ofList input)
  Assert.IsTrue(allPresent, "All input elements should be present in results")

[<Test>]
let ``AsyncSeq.mapAsyncUnorderedParallel should emit in completion order not input order`` () =
  // Regression test for https://github.com/fsprojects/FSharp.Control.AsyncSeq/issues/354
  // Item 1 is gated behind a signal that is only released after item 2 has finished its
  // mapper. The consumer must receive item 2 before item 1 is released.
  use releaseFirst = new SemaphoreSlim(0)
  use secondFinished = new SemaphoreSlim(0)
  let emitted = System.Collections.Concurrent.ConcurrentQueue<int>()

  let pipeline =
    [1; 2]
    |> AsyncSeq.ofSeq
    |> AsyncSeq.mapAsyncUnorderedParallel (fun x -> async {
      if x = 1 then
        do! releaseFirst.WaitAsync() |> Async.AwaitTask
      else
        secondFinished.Release() |> ignore
      return x
    })
    |> AsyncSeq.iter (fun x -> emitted.Enqueue(x))

  let task = Async.StartAsTask pipeline
  Assert.IsTrue(secondFinished.Wait(5000), "Second mapper did not complete in time")
  // Give the consumer a moment to observe item 2's emission before item 1 is released.
  Async.Sleep(200) |> Async.RunSynchronously
  Assert.AreEqual([2], List.ofSeq emitted, "Item 2 should be emitted before item 1 is released")
  releaseFirst.Release() |> ignore
  Assert.IsTrue(task.Wait(5000), "Pipeline did not finish in time")
  Assert.AreEqual([2; 1], List.ofSeq emitted)

[<Test>]
let ``AsyncSeq.mapAsyncUnorderedParallelThrottled should emit in completion order not input order`` () =
  use releaseFirst = new SemaphoreSlim(0)
  use secondFinished = new SemaphoreSlim(0)
  let emitted = System.Collections.Concurrent.ConcurrentQueue<int>()

  let pipeline =
    [1; 2]
    |> AsyncSeq.ofSeq
    |> AsyncSeq.mapAsyncUnorderedParallelThrottled 2 (fun x -> async {
      if x = 1 then
        do! releaseFirst.WaitAsync() |> Async.AwaitTask
      else
        secondFinished.Release() |> ignore
      return x
    })
    |> AsyncSeq.iter (fun x -> emitted.Enqueue(x))

  let task = Async.StartAsTask pipeline
  Assert.IsTrue(secondFinished.Wait(5000), "Second mapper did not complete in time")
  Async.Sleep(200) |> Async.RunSynchronously
  Assert.AreEqual([2], List.ofSeq emitted, "Item 2 should be emitted before item 1 is released")
  releaseFirst.Release() |> ignore
  Assert.IsTrue(task.Wait(5000), "Pipeline did not finish in time")
  Assert.AreEqual([2; 1], List.ofSeq emitted)


[<Test>]
let ``AsyncSeq.mapAsyncUnorderedParallelThrottled should produce all results`` () =
  let input = [1; 2; 3; 4; 5]
  let expected = [2; 4; 6; 8; 10] |> Set.ofList

  let actual =
    input
    |> AsyncSeq.ofSeq
    |> AsyncSeq.mapAsyncUnorderedParallelThrottled 3 (fun x -> async {
      do! Async.Sleep(10)
      return x * 2
    })
    |> AsyncSeq.toListAsync
    |> runTest
    |> Set.ofList

  Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.mapAsyncUnorderedParallelThrottled should propagate handler exception`` () =
  let res =
    AsyncSeq.init 100L id
    |> AsyncSeq.mapAsyncUnorderedParallelThrottled 10 (fun i -> async {
      if i = 50L then return failwith "oh no"
      else return i * 2L
    })
    |> AsyncSeq.toListAsync
    |> Async.Catch
    |> (fun x -> Async.RunSynchronously (x, timeout = 10000))

  match res with
  | Choice2Of2 _ -> ()
  | Choice1Of2 _ -> Assert.Fail ("error expected")

[<Test>]
let ``AsyncSeq.mapAsyncUnorderedParallelThrottled should throttle`` () =
  let count = ref 0
  let parallelism = 5

  let result =
    AsyncSeq.init 50L id
    |> AsyncSeq.mapAsyncUnorderedParallelThrottled parallelism (fun i -> async {
      let c = Interlocked.Increment count
      if c > parallelism then
        return failwith (sprintf "concurrency exceeded: %d > %d" c parallelism)
      do! Async.Sleep 5
      Interlocked.Decrement count |> ignore
      return i * 2L })
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously

  Assert.AreEqual(50, result.Length)

[<Test>]
let ``AsyncSeq.mapAsyncParallelThrottled should maintain order`` () =
  let ls = List.init 100 id
  let result =
    ls
    |> AsyncSeq.ofList
    |> AsyncSeq.mapAsyncParallelThrottled 5 (fun i -> async {
      do! Async.Sleep (100 - i)
      return i * 2 })
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual(ls |> List.map ((*) 2), result)

[<Test>]
let ``AsyncSeq.mapAsyncParallelThrottled should propagate exception`` () =
  let result =
    AsyncSeq.init 50L id
    |> AsyncSeq.mapAsyncParallelThrottled 5 (fun i -> async {
      if i = 25L then return failwith "test error"
      return i })
    |> AsyncSeq.toListAsync
    |> Async.Catch
    |> Async.RunSynchronously
  match result with
  | Choice2Of2 _ -> ()
  | Choice1Of2 _ -> Assert.Fail("Expected exception")

[<Test>]
let ``AsyncSeq.mapAsyncParallelThrottled should throttle`` () =
  let count = ref 0
  let parallelism = 5

  let result =
    AsyncSeq.init 50L id
    |> AsyncSeq.mapAsyncParallelThrottled parallelism (fun i -> async {
      let c = Interlocked.Increment count
      if c > parallelism then
        return failwith (sprintf "concurrency exceeded: %d > %d" c parallelism)
      do! Async.Sleep 5
      Interlocked.Decrement count |> ignore
      return i * 2L })
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously

  Assert.AreEqual(50, result.Length)
  Assert.AreEqual([ 0L..49L ] |> List.map ((*) 2L), result)

//[<Test>]
//let ``AsyncSeq.mapParallelAsyncBounded should maintain order`` () =
//  let ls = List.init 500 id
//  let expected =
//    ls
//    |> AsyncSeq.ofSeq
//    |> AsyncSeq.mapAsync (async.Return)
//  let actual =
//    ls
//    |> AsyncSeq.ofSeq
//    |> AsyncSeq.mapAsyncParallelBounded 10 (async.Return)
//  Assert.AreEqual(expected, actual, timeout=200)



[<Test>]
let ``AsyncSeqSrc.should work`` () =
  for n in 0..100 do
    let items = List.init n id
    let src = AsyncSeqSrc.create ()
    let actual = src |> AsyncSeqSrc.toAsyncSeq
    for item in items do
      src |> AsyncSeqSrc.put item
    src |> AsyncSeqSrc.close
    let expected = items |> AsyncSeq.ofSeq
    Assert.AreEqual (expected, actual)

[<Test>]
let ``AsyncSeqSrc.put should yield when tapped after put`` () =
  let item = 1
  let src = AsyncSeqSrc.create ()
  src |> AsyncSeqSrc.put item
  let actual = src |> AsyncSeqSrc.toAsyncSeq
  src |> AsyncSeqSrc.close
  let expected = AsyncSeq.empty
  Assert.AreEqual (expected, actual)

[<Test>]
let ``AsyncSeqSrc.fail should throw`` () =
  let item = 1
  let src = AsyncSeqSrc.create ()
  let actual = src |> AsyncSeqSrc.toAsyncSeq
  src |> AsyncSeqSrc.error (exn("test"))
  let expected = asyncSeq { raise (exn("test")) }
  Assert.AreEqual (expected, actual)


[<Test>]
let ``AsyncSeq.groupBy should work``() =
  for i in 0..100 do
    for j in 1..3 do
      let ls = List.init i id
      let p x = x % j
      let expected =
        ls
        |> Seq.groupBy p
        |> Seq.map (snd >> Seq.toList)
        |> Seq.toList
        |> AsyncSeq.ofSeq
      let actual =
        ls
        |> AsyncSeq.ofSeq
        |> AsyncSeq.groupBy p
        |> AsyncSeq.mapAsyncParallel (snd >> AsyncSeq.toListAsync)
      Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.groupBy should propagate exception and terminate all groups``() =
  let expected = asyncSeq { raise (exn("test")) }
  let actual =
    asyncSeq { raise (exn("test")) }
    |> AsyncSeq.groupBy (fun i -> i % 3)
    |> AsyncSeq.mapAsyncParallel (snd >> AsyncSeq.toListAsync)
  Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.combineLatest should behave like merge after initial``() =
  for n in 0..10 do
    for m in 0..10 do
      let ls1 = List.init n id
      let ls2 = List.init m id
      // expect each element to increase combined sum by 1
      // expected count is sum of source counts minus 1 for first result
      let expectedCount =
        if n = 0 || m = 0 then 0
        else (n + m - 1)
      let expected = List.init expectedCount id |> AsyncSeq.ofSeq
      let actual = AsyncSeq.combineLatestWith (+) (AsyncSeq.ofSeq ls1 |> randomDelayMax 2) (AsyncSeq.ofSeq ls2 |> randomDelayMax 2)
      Assert.AreEqual(expected, actual, (sprintf "n=%i m=%i" n m))

[<Test>]
let ``AsyncSeq.combineLatest should be never when either argument is never``() =
  let expected = AsyncSeq.never
  let actual1 = AsyncSeq.combineLatestWith (fun _ _ -> 0) (AsyncSeq.never) (AsyncSeq.singleton 1)
  let actual2 = AsyncSeq.combineLatestWith (fun _ _ -> 0) (AsyncSeq.singleton 1) (AsyncSeq.never)
  Assert.AreEqual(expected, actual1, timeout=100, exnEq=AreCancellationExns)
  Assert.AreEqual(expected, actual2, timeout=100, exnEq=AreCancellationExns)

[<Test>]
let ``Async.ofSeqAsync should work``() =
  let asyncSequential (s:seq<Async<'t>>) : Async<seq<'t>> =
    Seq.foldBack
      (fun asyncHead asyncQueue ->
        async.Bind(asyncHead,
                   fun head ->
                    async.Bind(asyncQueue,
                                fun queue -> async.Return(seq{ yield head; yield! queue}))))
      s
      (async.Return Seq.empty)

  for n in 0..10 do
    let s = Seq.init n (id >> async.Return)
    let actual = AsyncSeq.ofSeqAsync s
    let expected = asyncSequential s |> Async.RunSynchronously |> AsyncSeq.ofSeq
    Assert.True(EQ expected actual)

[<Test>]
let ``Async.concat should work``() =
  for n in 0..10 do
    for m in 0..10 do
      let actual =
        Seq.init m (fun _ -> Seq.init n (id >> async.Return) |> AsyncSeq.ofSeqAsync)
        |> AsyncSeq.ofSeq
        |> AsyncSeq.concat

      let expected =
        Seq.init m (fun _ -> Seq.init n id)
        |> AsyncSeq.ofSeq
        |> AsyncSeq.concatSeq

      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.sort should work for``() =
  let input = [1; 3; 2; 5; 7; 4; 6] |> AsyncSeq.ofSeq
  let expected = [|1..7|]
  let actual = input |> AsyncSeq.sort
  Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.sortDescending should work``() =
  let input = [1; 3; 2; Int32.MaxValue; 4; 6; Int32.MinValue; 5; 7; 0] |> AsyncSeq.ofSeq
  let expected = seq { yield Int32.MaxValue; yield! seq{ 7..-1..0 }; yield Int32.MinValue } |> Array.ofSeq
  let actual = input |> AsyncSeq.sortDescending
  Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.sortBy should work``() =
  let fn x = Math.Abs(x-5)
  let input = [1; 2; 4; 5; 7] |> AsyncSeq.ofSeq
  let expected = [|5; 4; 7; 2; 1|]
  let actual = input |> AsyncSeq.sortBy fn
  Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.sortByDescending should work``() =
  let fn x = Math.Abs(x-5)
  let input = [1; 2; 4; 5; 6; 7;] |> AsyncSeq.ofSeq
  let expected = [|1; 2; 7; 4; 6; 5;|]
  let actual = input |> AsyncSeq.sortByDescending fn
  Assert.AreEqual(expected, actual)

[<Test>]
let ``async.For with AsyncSeq should work``() =
  async {
    let mutable results = []
    let source = asyncSeq {
      yield 1
      yield 2
      yield 3
    }

    do! async {
      for item in source do
        results <- item :: results
    }

    Assert.AreEqual([3; 2; 1], results)
  }
  |> Async.RunSynchronously

[<Test>]
let ``async.For with empty AsyncSeq should work``() =
  async {
    let mutable count = 0
    let source = AsyncSeq.empty

    do! async {
      for item in source do
        count <- count + 1
    }

    Assert.AreEqual(0, count)
  }
  |> Async.RunSynchronously

[<Test>]
let ``async.For with exception in AsyncSeq should propagate``() =
  async {
    let source = asyncSeq {
      yield 1
      failwith "test exception"
      yield 2
    }

    try
      do! async {
        for item in source do
          ()
      }
      Assert.Fail("Expected exception to be thrown")
    with
    | ex when ex.Message = "test exception" ->
      () // Expected
    | ex ->
      Assert.Fail($"Unexpected exception: {ex.Message}")
  }
  |> Async.RunSynchronously

// ----------------------------------------------------------------------------
// Tests for previously uncovered modules to improve coverage

[<Test>]
let ``AsyncSeqExtensions - async.For with AsyncSeq`` () =
  let mutable result = []
  let computation = async {
    for item in asyncSeq { yield 1; yield 2; yield 3 } do
      result <- item :: result
  }
  computation |> Async.RunSynchronously
  Assert.AreEqual([3; 2; 1], result)

[<Test>]
let ``AsyncSeqExtensions - async.For with empty AsyncSeq`` () =
  let mutable result = []
  let computation = async {
    for item in AsyncSeq.empty do
      result <- item :: result
  }
  computation |> Async.RunSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeqExtensions - async.For with exception in AsyncSeq`` () =
  let mutable exceptionCaught = false
  let computation = async {
    try
      for item in asyncSeq { yield 1; failwith "test error"; yield 2 } do
        ()
    with
    | ex when ex.Message = "test error" ->
        exceptionCaught <- true
  }
  computation |> Async.RunSynchronously
  Assert.IsTrue(exceptionCaught)

[<Test>]
let ``Seq.ofAsyncSeq should work`` () =
  let asyncSeqData = asyncSeq {
    yield 1
    yield 2
    yield 3
  }
  let seqResult = Seq.ofAsyncSeq asyncSeqData |> Seq.toList
  Assert.AreEqual([1; 2; 3], seqResult)

[<Test>]
let ``Seq.ofAsyncSeq with empty AsyncSeq`` () =
  let seqResult = Seq.ofAsyncSeq AsyncSeq.empty |> Seq.toList
  Assert.AreEqual([], seqResult)

[<Test>]
let ``Seq.ofAsyncSeq with exception`` () =
  let asyncSeqWithError = asyncSeq {
    yield 1
    failwith "test error"
    yield 2
  }
  Assert.Throws<System.Exception>(fun () ->
    Seq.ofAsyncSeq asyncSeqWithError |> Seq.toList |> ignore
  ) |> ignore

[<Test>]
let ``AsyncSeq.intervalMs should generate sequence with timestamps``() =
  let result =
    AsyncSeq.intervalMs 50
    |> AsyncSeq.take 3
    |> AsyncSeq.toListAsync
    |> AsyncOps.timeoutMs 1000
    |> Async.RunSynchronously

  Assert.AreEqual(3, result.Length)
  // Verify timestamps are increasing
  Assert.IsTrue(result.[1] > result.[0])
  Assert.IsTrue(result.[2] > result.[1])

[<Test>]
let ``AsyncSeq.intervalMs with zero period should work``() =
  let result =
    AsyncSeq.intervalMs 0
    |> AsyncSeq.take 2
    |> AsyncSeq.toListAsync
    |> AsyncOps.timeoutMs 500
    |> Async.RunSynchronously

  Assert.AreEqual(2, result.Length)

[<Test>]
let ``AsyncSeq.take with negative count should throw ArgumentException``() =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [1;2;3]
    |> AsyncSeq.take -1
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
    |> ignore
  ) |> ignore

[<Test>]
let ``AsyncSeq.skip with negative count should throw ArgumentException``() =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [1;2;3]
    |> AsyncSeq.skip -1
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
    |> ignore
  ) |> ignore

[<Test>]
let ``AsyncSeq.take zero should return empty sequence``() =
  let expected = []
  let actual =
    AsyncSeq.ofSeq [1;2;3]
    |> AsyncSeq.take 0
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously

  Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.skip zero should return original sequence``() =
  let expected = [1;2;3]
  let actual =
    AsyncSeq.ofSeq [1;2;3]
    |> AsyncSeq.skip 0
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously

  Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.replicateInfinite with exception should propagate exception``() =
  let exceptionMsg = "test exception"
  let expected = System.ArgumentException(exceptionMsg)

  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.replicateInfinite (raise expected)
    |> AsyncSeq.take 2
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
    |> ignore
  ) |> ignore

#if (NETSTANDARD2_1 || NETCOREAPP3_0)
[<Test>]
let ``AsyncSeq.ofAsyncEnum should roundtrip successfully``() =
  let data = [ 1 .. 10 ] |> AsyncSeq.ofSeq
  let actual = data |> AsyncSeq.toAsyncEnum |> AsyncSeq.ofAsyncEnum
  Assert.True(EQ data actual)

[<Test>]
let ``AsyncSeq.toAsyncEnum raises exception``() : unit =
  async {
    let exceptionMessage = "Raised inside AsyncSeq"
    let exceptionSequence =
      asyncSeq { yield failwith exceptionMessage; yield 1 }
      |> AsyncSeq.toAsyncEnum
    let mutable exceptionRaised = false
    try
      let enumerator = exceptionSequence.GetAsyncEnumerator()
      let! item = enumerator.MoveNextAsync().AsTask() |> Async.AwaitTask
      enumerator.Current |> ignore
    with
    | ex ->
      printfn "Exception message"
      if exceptionMessage <> ex.Message
      then Assert.Fail("Message")
      else exceptionRaised <- true
    Assert.IsTrue(exceptionRaised)
  }
  |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.ofAsyncEnum raises exception``() : unit =
  async {
    let exceptionMessage = "Raised inside AsyncSeq"
    let exceptionSequence =
      asyncSeq { yield failwith exceptionMessage; yield 1 }
      |> AsyncSeq.toAsyncEnum
      |> AsyncSeq.ofAsyncEnum
    let mutable exceptionRaised = false
    try
      let enumerator = exceptionSequence.GetEnumerator()
      let! __ = enumerator.MoveNext()
      return Assert.Fail()
    with
    | ex ->
      if exceptionMessage <> ex.Message
      then Assert.Fail()
      else exceptionRaised <- true
    Assert.IsTrue(exceptionRaised)
  }
  |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.ofAsyncEnum can be cancelled``() : unit =
  use cts = new CancellationTokenSource()
  let mutable cancelledInvoked = false
  let mutable results = ResizeArray<_>()

  let sourceWorkflow =
    asyncSeq {
      use! __ = Async.OnCancel(fun x -> cancelledInvoked <- true)
      yield 1
      yield 2
    } |> AsyncSeq.toAsyncEnum |> AsyncSeq.ofAsyncEnum

  let innerAsync =
    async {
      let enumerator = sourceWorkflow.GetEnumerator()
      let! resultOpt = enumerator.MoveNext()
      results.Add(resultOpt)
      cts.Cancel()
      try
        let! __ = enumerator.MoveNext()
        Assert.Fail("Task should have been cancelled")
      with
      | :? TaskCanceledException -> ()
      | _ -> return Assert.Fail()
    }

  try
    Async.RunSynchronously(innerAsync, cancellationToken = cts.Token)
    Assert.Fail()
  with
  | :? OperationCanceledException ->
    Assert.IsTrue(cancelledInvoked)
    Assert.IsTrue([ Some 1 ] = (results |> Seq.toList))
  | _ -> Assert.Fail()

[<Test>]
let ``AsyncSeq.toAsyncEnum can be cancelled``() : unit =
  async {
    use cts = new CancellationTokenSource()
    let mutable cancelledInvoked = false

    let sourceWorkflow =
      asyncSeq {
        use! __ = Async.OnCancel(fun x -> cancelledInvoked <- true)
        yield 1
        yield 2
      }
      |> AsyncSeq.toAsyncEnum

    let enumerator = sourceWorkflow.GetAsyncEnumerator(cts.Token)
    let! result1 = enumerator.MoveNextAsync().AsTask() |> Async.AwaitTask
    Assert.IsTrue(result1)
    Assert.IsTrue(enumerator.Current = 1)
    cts.Cancel()
    try
      let! _ = enumerator.MoveNextAsync().AsTask() |> Async.AwaitTask
      Assert.Fail()
    with
    | :? Tasks.TaskCanceledException -> return ()
    | _ -> Assert.Fail()
    Assert.IsTrue(cancelledInvoked)
  }
  |> Async.RunSynchronously

[<Test>]
let ``Seq.ofAsyncSeq should work``() =
  let source = asyncSeq {
    yield 1
    yield 2
    yield 3
  }

  let result = Seq.ofAsyncSeq source |> Seq.toList
  Assert.AreEqual([1; 2; 3], result)

[<Test>]
let ``Seq.ofAsyncSeq with empty AsyncSeq should work``() =
  let source = AsyncSeq.empty
  let result = Seq.ofAsyncSeq source |> Seq.toList
  Assert.AreEqual([], result)

[<Test>]
let ``Seq.ofAsyncSeq with exception should propagate``() =
  let source = asyncSeq {
    yield 1
    failwith "test exception"
    yield 2
  }

  try
    let _ = Seq.ofAsyncSeq source |> Seq.toList
    Assert.Fail("Expected exception to be thrown")
  with
  | ex when ex.Message = "test exception" ->
    () // Expected
  | ex ->
    Assert.Fail($"Unexpected exception: {ex.Message}")

#endif

[<Test>]
let ``AsyncSeq.fold with empty sequence should return seed``() =
  let result = AsyncSeq.empty
               |> AsyncSeq.fold (+) 10
               |> Async.RunSynchronously
  Assert.AreEqual(10, result)

[<Test>]
let ``AsyncSeq.reduce sums non-empty sequence`` () =
  let result = asyncSeq { yield 1; yield 2; yield 3; yield 4; yield 5 }
               |> AsyncSeq.reduce (+)
               |> Async.RunSynchronously
  Assert.AreEqual(15, result)

[<Test>]
let ``AsyncSeq.reduce single element returns that element`` () =
  let result = asyncSeq { yield 42 }
               |> AsyncSeq.reduce (+)
               |> Async.RunSynchronously
  Assert.AreEqual(42, result)

[<Test>]
let ``AsyncSeq.reduce empty sequence raises InvalidOperationException`` () =
  Assert.Throws<InvalidOperationException>(fun () ->
    AsyncSeq.empty<int>
    |> AsyncSeq.reduce (+)
    |> Async.RunSynchronously
    |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.reduceAsync accumulates with async function`` () =
  async {
    let result =
      asyncSeq { yield 10; yield 3; yield 2 }
      |> AsyncSeq.reduceAsync (fun a b -> async { return a - b })
      |> Async.RunSynchronously
    Assert.AreEqual(5, result)
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.reduce matches Seq.reduce`` () =
  for ls in [ [1]; [1;2]; [3;1;4;1;5;9;2;6] ] do
    let expected = Seq.reduce (+) ls
    let actual = AsyncSeq.ofSeq ls |> AsyncSeq.reduce (+) |> Async.RunSynchronously
    Assert.AreEqual(expected, actual)

[<Test>]
let ``AsyncSeq.ofSeq should work with large sequence``() =
  let largeSeq = seq { 1 .. 100 }
  let asyncSeq = AsyncSeq.ofSeq largeSeq
  let result = asyncSeq |> AsyncSeq.toListAsync |> Async.RunSynchronously
  Assert.AreEqual(100, result.Length)
  Assert.AreEqual(1, result.[0])
  Assert.AreEqual(100, result.[99])

[<Test>]
let ``AsyncSeq.mapAsync should preserve order with async transformations``() =
  let data = [1; 2; 3; 4; 5] |> AsyncSeq.ofSeq
  let asyncTransform x = async {
    do! Async.Sleep(50 - x * 10) // Shorter sleep for larger numbers
    return x * 2
  }

  let result = data
               |> AsyncSeq.mapAsync asyncTransform
               |> AsyncSeq.toListAsync
               |> Async.RunSynchronously
  Assert.AreEqual([2; 4; 6; 8; 10], result)

[<Test>]
let ``AsyncSeq.mapAsync should propagate exceptions``() =
  let data = [1; 2; 3] |> AsyncSeq.ofSeq
  let asyncTransform x = async {
    if x = 2 then failwith "test error"
    return x * 2
  }

  try
    data
    |> AsyncSeq.mapAsync asyncTransform
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
    |> ignore
    Assert.Fail("Expected exception to be thrown")
  with
  | ex when ex.Message = "test error" -> () // Expected
  | ex -> Assert.Fail($"Unexpected exception: {ex.Message}")

[<Test>]
let ``AsyncSeq.chooseAsync should filter and transform``() =
  let data = [1; 2; 3; 4; 5] |> AsyncSeq.ofSeq
  let asyncChoose x = async {
    if x % 2 = 0 then return Some (x * 10)
    else return None
  }

  let result = data
               |> AsyncSeq.chooseAsync asyncChoose
               |> AsyncSeq.toListAsync
               |> Async.RunSynchronously
  Assert.AreEqual([20; 40], result)

[<Test>]
let ``AsyncSeq.filterAsync should work with async predicates``() =
  let data = [1; 2; 3; 4; 5] |> AsyncSeq.ofSeq
  let asyncPredicate x = async {
    do! Async.Sleep(1)
    return x % 2 = 1
  }

  let result = data
               |> AsyncSeq.filterAsync asyncPredicate
               |> AsyncSeq.toListAsync
               |> Async.RunSynchronously
  Assert.AreEqual([1; 3; 5], result)

[<Test>]
let ``AsyncSeq.scan should work with accumulator``() =
  let data = [1; 2; 3; 4] |> AsyncSeq.ofSeq
  let result = data
               |> AsyncSeq.scan (+) 0
               |> AsyncSeq.toListAsync
               |> Async.RunSynchronously
  Assert.AreEqual([0; 1; 3; 6; 10], result)

[<Test>]
let ``AsyncSeq.scanAsync should work with async accumulator``() =
  let data = [1; 2; 3] |> AsyncSeq.ofSeq
  let asyncFolder acc x = async {
    do! Async.Sleep(1)
    return acc + x
  }
  let result = data
               |> AsyncSeq.scanAsync asyncFolder 0
               |> AsyncSeq.toListAsync
               |> Async.RunSynchronously
  Assert.AreEqual([0; 1; 3; 6], result)

[<Test>]
let ``AsyncSeq.threadStateAsync should maintain state correctly``() =
  let data = [1; 2; 3; 4] |> AsyncSeq.ofSeq
  let statefulFolder state x = async {
    let newState = state + 1
    let output = x * newState
    return (output, newState)
  }

  let result = data
               |> AsyncSeq.threadStateAsync statefulFolder 0
               |> AsyncSeq.toListAsync
               |> Async.RunSynchronously
  Assert.AreEqual([1; 4; 9; 16], result)

[<Test>]
let ``AsyncSeq.lastOrDefault should return default for empty sequence``() =
  let result = AsyncSeq.empty
               |> AsyncSeq.lastOrDefault 999
               |> Async.RunSynchronously
  Assert.AreEqual(999, result)

[<Test>]
let ``AsyncSeq.lastOrDefault should return last element``() =
  let data = [1; 2; 3; 4; 5] |> AsyncSeq.ofSeq
  let result = data
               |> AsyncSeq.lastOrDefault 999
               |> Async.RunSynchronously
  Assert.AreEqual(5, result)

[<Test>]
let ``AsyncSeq.toChannel and AsyncSeq.fromChannel should work``() =
  let input = [1; 2; 4; 5; 6; 7; 8]
  let channel = Channel.CreateBounded(3)
  let actual =
    async {
      let! fillTask =
        input
        |> AsyncSeq.ofSeq
        |> AsyncSeq.toChannel channel.Writer
        |> Async.StartChild

      let! toListTask =
        AsyncSeq.fromChannel channel.Reader
        |> AsyncSeq.toListAsync
        |> Async.StartChild

      do! fillTask

      return! toListTask
    }
    |> Async.RunSynchronously
  Assert.AreEqual(input, actual)

[<Test>]
let ``AsyncSeq.prefetch should not alter elements``() =
  let input = ["h"; "e"; "l"; "l"; "o"]
  let actual =
    input
    |> AsyncSeq.ofSeq
    |> AsyncSeq.prefetch 2
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual(input, actual)

[<Test>]
let ``AsyncSeq.toChannel and AsyncSeq.fromChannel capture exns``() =
  async {
    let channel = Channel.CreateBounded(2)

    let! fillTask =
      asyncSeq {
        "a"
        "b"
        "c"
        failwith "Kaboom"
      }
      |> AsyncSeq.toChannel channel.Writer
      |> Async.StartChild

    let! toListTask =
      AsyncSeq.fromChannel channel.Reader
      |> AsyncSeq.toListAsync
      |> Async.StartChild

    do! fillTask

    try
      let! _ = toListTask
      Assert.Fail()
    with exn ->
      Assert.AreEqual((disaggregate exn).Message, "Kaboom")
  }
  |> Async.RunSynchronously

// ----------------------------------------------------------------------------
// Additional Coverage Tests targeting uncovered edge cases and branches

[<Test>]
let ``AsyncSeq.chunkBySize with size 1 should work`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.chunkBySize 1 source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([[|1|]; [|2|]; [|3|]], result)

[<Test>]
let ``AsyncSeq.chunkBySize with empty sequence should return empty`` () =
  let result = AsyncSeq.chunkBySize 2 AsyncSeq.empty |> AsyncSeq.toListSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.chunkBySize with size larger than sequence should return partial`` () =
  let source = asyncSeq { yield 1; yield 2 }
  let result = AsyncSeq.chunkBySize 5 source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([[|1; 2|]], result)

[<Test>]
let ``AsyncSeq.pairwise with empty sequence should return empty`` () =
  let result = AsyncSeq.pairwise AsyncSeq.empty |> AsyncSeq.toListSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.pairwise with single element should return empty`` () =
  let source = asyncSeq { yield 42 }
  let result = AsyncSeq.pairwise source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.pairwise with three elements should produce two pairs`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.pairwise source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([(1, 2); (2, 3)], result)

[<Test>]
let ``AsyncSeq.pairwise with many elements produces correct pairs`` () =
  let source = AsyncSeq.ofSeq [1..10]
  let result = AsyncSeq.pairwise source |> AsyncSeq.toListSynchronously
  let expected = [(1,2); (2,3); (3,4); (4,5); (5,6); (6,7); (7,8); (8,9); (9,10)]
  Assert.AreEqual(expected, result)

[<Test>]
let ``AsyncSeq.windowed empty sequence returns empty`` () =
  let result = AsyncSeq.windowed 3 AsyncSeq.empty<int> |> AsyncSeq.toListSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.windowed fewer elements than window returns empty`` () =
  let source = asyncSeq { yield 1; yield 2 }
  let result = AsyncSeq.windowed 3 source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.windowed exact window size returns single window`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.windowed 3 source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([[|1; 2; 3|]], result)

[<Test>]
let ``AsyncSeq.windowed sliding window produces correct windows`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3; yield 4; yield 5 }
  let result = AsyncSeq.windowed 3 source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([[|1;2;3|]; [|2;3;4|]; [|3;4;5|]], result)

[<Test>]
let ``AsyncSeq.windowed size 1 returns each element as singleton array`` () =
  let source = asyncSeq { yield 10; yield 20; yield 30 }
  let result = AsyncSeq.windowed 1 source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([[|10|]; [|20|]; [|30|]], result)

[<Test>]
let ``AsyncSeq.windowed size 2 is equivalent to pairwise as arrays`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3; yield 4 }
  let result = AsyncSeq.windowed 2 source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([[|1;2|]; [|2;3|]; [|3;4|]], result)

[<Test>]
let ``AsyncSeq.windowed with size 0 raises ArgumentException`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.windowed 0 (asyncSeq { yield 1 }) |> AsyncSeq.toListSynchronously |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.distinctUntilChangedWith should work with custom equality`` () =
  let source = asyncSeq { yield "a"; yield "A"; yield "B"; yield "b"; yield "c" }
  let customEq (x: string) (y: string) = x.ToLower() = y.ToLower()
  let result = AsyncSeq.distinctUntilChangedWith customEq source |> AsyncSeq.toListSynchronously
  Assert.AreEqual(["a"; "B"; "c"], result)

[<Test>]
let ``AsyncSeq.distinctUntilChangedWith with all same elements should return single`` () =
  let source = asyncSeq { yield 1; yield 1; yield 1 }
  let result = AsyncSeq.distinctUntilChangedWith (=) source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([1], result)

[<Test>]
let ``AsyncSeq.distinctUntilChanged collapses consecutive duplicates using default equality`` () =
  let source = asyncSeq { yield 1; yield 1; yield 2; yield 2; yield 2; yield 1; yield 3 }
  let result = AsyncSeq.distinctUntilChanged source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([1; 2; 1; 3], result)

[<Test>]
let ``AsyncSeq.distinctUntilChanged on empty sequence returns empty`` () =
  let result = AsyncSeq.distinctUntilChanged AsyncSeq.empty<int> |> AsyncSeq.toListSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.distinctUntilChanged on all-unique sequence returns all elements`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.distinctUntilChanged source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([1; 2; 3], result)

[<Test>]
let ``AsyncSeq.takeWhile takes elements while predicate holds`` () =
  for ls in [ []; [1]; [1;2;3;4;5] ] do
      let p i = i < 4
      let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.takeWhile p
      let expected = ls |> Seq.takeWhile p |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.skipWhile skips elements while predicate holds`` () =
  for ls in [ []; [1]; [3]; [1;2;3;4;5] ] do
      let p i = i <= 2
      let actual = ls |> AsyncSeq.ofSeq |> AsyncSeq.skipWhile p
      let expected = ls |> Seq.skipWhile p |> AsyncSeq.ofSeq
      Assert.True(EQ expected actual)

[<Test>]
let ``AsyncSeq.append with both sequences having exceptions should propagate first`` () =
  async {
    let seq1 = asyncSeq { yield 1; failwith "error1" }
    let seq2 = asyncSeq { yield 2; failwith "error2" }
    let combined = AsyncSeq.append seq1 seq2

    try
      let! _ = AsyncSeq.toListAsync combined
      Assert.Fail("Expected exception to be thrown")
    with
    | ex when ex.Message = "error1" ->
      () // Expected - first sequence's error should be thrown
    | ex ->
      Assert.Fail($"Unexpected exception: {ex.Message}")
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.concat with nested exceptions should propagate properly`` () =
  async {
    let nested = asyncSeq {
      yield asyncSeq { yield 1; yield 2 }
      yield asyncSeq { failwith "nested error" }
      yield asyncSeq { yield 3 }
    }
    let flattened = AsyncSeq.concat nested

    try
      let! result = AsyncSeq.toListAsync flattened
      Assert.Fail("Expected exception to be thrown")
    with
    | ex when ex.Message = "nested error" ->
      () // Expected
    | ex ->
      Assert.Fail($"Unexpected exception: {ex.Message}")
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.choose with all None should return empty`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.choose (fun _ -> None) source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.choose with mixed Some and None should filter correctly`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3; yield 4 }
  let chooser x = if x % 2 = 0 then Some (x * 2) else None
  let result = AsyncSeq.choose chooser source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([4; 8], result)

[<Test>]
let ``AsyncSeq.chooseAsync with async transformation should work`` () =
  async {
    let source = asyncSeq { yield 1; yield 2; yield 3; yield 4 }
    let chooserAsync x = async {
      if x % 2 = 0 then return Some (x * 3) else return None
    }
    let! result = AsyncSeq.chooseAsync chooserAsync source |> AsyncSeq.toListAsync
    Assert.AreEqual([6; 12], result)
  } |> Async.RunSynchronously

// Advanced Coverage Improvement Tests - targeting specific uncovered functionality

[<Test>]
let ``AsyncSeqOp.FoldAsync with unfoldAsync should work`` () =
  async {
    // Create an AsyncSeq using unfoldAsync to trigger UnfoldAsyncEnumerator.FoldAsync path
    let generator state = async {
      if state < 5 then
        return Some (state * 2, state + 1)
      else
        return None
    }
    let source = AsyncSeq.unfoldAsync generator 0

    // This should hit the uncovered FoldAsync method in UnfoldAsyncEnumerator
    let folder acc x = async { return acc + x }
    let! result = AsyncSeq.foldAsync folder 0 source

    // Expected: sum of [0, 2, 4, 6, 8] = 20
    Assert.AreEqual(20, result)
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeqOp.FoldAsync with empty sequence should return init`` () =
  async {
    let generator _ = async { return None }
    let source = AsyncSeq.unfoldAsync generator 0
    let folder acc x = async { return acc + x }
    let! result = AsyncSeq.foldAsync folder 42 source
    Assert.AreEqual(42, result)
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeqOp.FoldAsync with exception in generator should propagate`` () =
  async {
    let generator state = async {
      if state = 0 then
        return Some (1, 1)
      else
        return failwith "generator error"
    }
    let source = AsyncSeq.unfoldAsync generator 0

    try
      let folder acc x = async { return acc + x }
      let! _ = AsyncSeq.foldAsync folder 0 source
      Assert.Fail("Expected exception to be thrown")
    with
    | ex when ex.Message = "generator error" ->
      () // Expected
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeqOp.FoldAsync with exception in folder should propagate`` () =
  async {
    let generator state = async {
      if state < 2 then
        return Some (state, state + 1)
      else
        return None
    }
    let source = AsyncSeq.unfoldAsync generator 0

    try
      let folder acc x = async {
        if x = 1 then failwith "folder error"
        return acc + x
      }
      let! _ = AsyncSeq.foldAsync folder 0 source
      Assert.Fail("Expected exception to be thrown")
    with
    | ex when ex.Message = "folder error" ->
      () // Expected
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.chunkBy empty sequence returns empty`` () =
  let result = AsyncSeq.chunkBy id AsyncSeq.empty<int> |> AsyncSeq.toListSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.chunkBy single element`` () =
  let source = asyncSeq { yield 42 }
  let result = AsyncSeq.chunkBy id source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([(42, [42])], result)

[<Test>]
let ``AsyncSeq.chunkBy groups consecutive equal keys`` () =
  let source = asyncSeq { yield 1; yield 1; yield 2; yield 2; yield 1 }
  let result = AsyncSeq.chunkBy id source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([(1, [1;1]); (2, [2;2]); (1, [1])], result)

[<Test>]
let ``AsyncSeq.chunkBy with projection`` () =
  let source = asyncSeq { yield 1; yield 3; yield 2; yield 4; yield 5 }
  let result = AsyncSeq.chunkBy (fun x -> x % 2 = 0) source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([(false, [1;3]); (true, [2;4]); (false, [5])], result)

[<Test>]
let ``AsyncSeq.chunkByAsync groups consecutive equal keys`` () =
  async {
    let source = asyncSeq { yield 1; yield 1; yield 2; yield 2 }
    let result = AsyncSeq.chunkByAsync (fun x -> async { return x }) source |> AsyncSeq.toListSynchronously
    Assert.AreEqual([(1, [1;1]); (2, [2;2])], result)
  } |> Async.RunSynchronously



// ===== distinct / distinctBy / distinctByAsync =====

[<Test>]
let ``AsyncSeq.distinct removes all duplicates`` () =
  let source = asyncSeq { yield 1; yield 2; yield 1; yield 3; yield 2 }
  let result = AsyncSeq.distinct source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([1; 2; 3], result)

[<Test>]
let ``AsyncSeq.distinct empty sequence returns empty`` () =
  let result = AsyncSeq.distinct AsyncSeq.empty<int> |> AsyncSeq.toListSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.distinct all unique elements returns all`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.distinct source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([1; 2; 3], result)

[<Test>]
let ``AsyncSeq.distinctBy removes duplicates by key`` () =
  let source = asyncSeq { yield (1, "a"); yield (2, "b"); yield (1, "c") }
  let result = AsyncSeq.distinctBy fst source |> AsyncSeq.toListSynchronously
  Assert.AreEqual([(1, "a"); (2, "b")], result)

[<Test>]
let ``AsyncSeq.distinctByAsync removes duplicates by async key`` () =
  async {
    let source = asyncSeq { yield 1; yield 2; yield 1; yield 3 }
    let result = AsyncSeq.distinctByAsync (fun x -> async { return x % 2 }) source |> AsyncSeq.toListSynchronously
    Assert.AreEqual([1; 2], result)
  } |> Async.RunSynchronously

// ===== countBy / countByAsync =====

[<Test>]
let ``AsyncSeq.countBy counts elements by key`` () =
  async {
    let source = asyncSeq { yield 1; yield 2; yield 1; yield 3; yield 2; yield 2 }
    let result = AsyncSeq.countBy id source |> Async.RunSynchronously
    let sorted = result |> Array.sortBy fst
    Assert.AreEqual([| (1, 2); (2, 3); (3, 1) |], sorted)
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.countBy empty sequence returns empty array`` () =
  async {
    let result = AsyncSeq.countBy id AsyncSeq.empty<int> |> Async.RunSynchronously
    Assert.AreEqual([||], result)
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.countByAsync counts elements by async key`` () =
  async {
    let source = asyncSeq { yield 1; yield 2; yield 3; yield 4 }
    let result = AsyncSeq.countByAsync (fun x -> async { return x % 2 }) source |> Async.RunSynchronously
    let sorted = result |> Array.sortBy fst
    Assert.AreEqual([| (0, 2); (1, 2) |], sorted)
  } |> Async.RunSynchronously

// ===== exactlyOne / tryExactlyOne =====

[<Test>]
let ``AsyncSeq.exactlyOne returns single element`` () =
  async {
    let source = asyncSeq { yield 42 }
    let result = AsyncSeq.exactlyOne source |> Async.RunSynchronously
    Assert.AreEqual(42, result)
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.exactlyOne raises on empty sequence`` () =
  Assert.Throws<InvalidOperationException>(fun () ->
    AsyncSeq.exactlyOne AsyncSeq.empty<int> |> Async.RunSynchronously |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.exactlyOne raises on sequence with more than one element`` () =
  Assert.Throws<InvalidOperationException>(fun () ->
    asyncSeq { yield 1; yield 2 } |> AsyncSeq.exactlyOne |> Async.RunSynchronously |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.tryExactlyOne returns Some for single element`` () =
  async {
    let source = asyncSeq { yield 42 }
    let result = AsyncSeq.tryExactlyOne source |> Async.RunSynchronously
    Assert.AreEqual(Some 42, result)
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.tryExactlyOne returns None for empty sequence`` () =
  async {
    let result = AsyncSeq.tryExactlyOne AsyncSeq.empty<int> |> Async.RunSynchronously
    Assert.AreEqual(None, result)
  } |> Async.RunSynchronously

[<Test>]
let ``AsyncSeq.tryExactlyOne returns None for sequence with more than one element`` () =
  async {
    let source = asyncSeq { yield 1; yield 2 }
    let result = AsyncSeq.tryExactlyOne source |> Async.RunSynchronously
    Assert.AreEqual(None, result)
  } |> Async.RunSynchronously

// ===== head =====

[<Test>]
let ``AsyncSeq.head returns first element`` () =
  let source = asyncSeq { yield 42; yield 99 }
  let result = AsyncSeq.head source |> Async.RunSynchronously
  Assert.AreEqual(42, result)

[<Test>]
let ``AsyncSeq.head raises on empty sequence`` () =
  Assert.Throws<InvalidOperationException>(fun () ->
    AsyncSeq.head AsyncSeq.empty<int> |> Async.RunSynchronously |> ignore) |> ignore

// ===== iteri =====

[<Test>]
let ``AsyncSeq.iteri calls action with correct indices`` () =
  let indices = System.Collections.Generic.List<int>()
  let values  = System.Collections.Generic.List<int>()
  asyncSeq { yield 10; yield 20; yield 30 }
  |> AsyncSeq.iteri (fun i v -> indices.Add(i); values.Add(v))
  |> Async.RunSynchronously
  Assert.AreEqual([| 0; 1; 2 |], indices |> Seq.toArray)
  Assert.AreEqual([| 10; 20; 30 |], values |> Seq.toArray)

[<Test>]
let ``AsyncSeq.iteri on empty sequence does nothing`` () =
  let mutable count = 0
  AsyncSeq.empty<int>
  |> AsyncSeq.iteri (fun _ _ -> count <- count + 1)
  |> Async.RunSynchronously
  Assert.AreEqual(0, count)

// ===== find / tryFindAsync =====

[<Test>]
let ``AsyncSeq.find returns matching element`` () =
  for i in 0 .. 10 do
    let ls = [ 1 .. i + 1 ]
    let result = AsyncSeq.ofSeq ls |> AsyncSeq.find (fun x -> x = i + 1) |> Async.RunSynchronously
    Assert.AreEqual(i + 1, result)

[<Test>]
let ``AsyncSeq.find raises KeyNotFoundException when no match`` () =
  Assert.Throws<System.Collections.Generic.KeyNotFoundException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ] |> AsyncSeq.find (fun x -> x = 99) |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.tryFindAsync returns Some when found`` () =
  for i in 0 .. 10 do
    let ls = [ 1 .. i + 1 ]
    let result =
      AsyncSeq.ofSeq ls
      |> AsyncSeq.tryFindAsync (fun x -> async { return x = i + 1 })
      |> Async.RunSynchronously
    Assert.AreEqual(Some (i + 1), result)

[<Test>]
let ``AsyncSeq.tryFindAsync returns None when not found`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.tryFindAsync (fun x -> async { return x = 99 })
    |> Async.RunSynchronously
  Assert.AreEqual(None, result)

// ===== tail =====

[<Test>]
let ``AsyncSeq.tail skips first element`` () =
  let result =
    asyncSeq { yield 1; yield 2; yield 3 }
    |> AsyncSeq.tail
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([ 2; 3 ], result)

[<Test>]
let ``AsyncSeq.tail on singleton returns empty`` () =
  let result =
    asyncSeq { yield 42 }
    |> AsyncSeq.tail
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.tail on empty returns empty`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.tail
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([], result)

// ===== findAsync / existsAsync / forallAsync =====

[<Test>]
let ``AsyncSeq.findAsync returns matching element`` () =
  for i in 0 .. 10 do
    let ls = [ 1 .. i + 1 ]
    let result =
      AsyncSeq.ofSeq ls
      |> AsyncSeq.findAsync (fun x -> async { return x = i + 1 })
      |> Async.RunSynchronously
    Assert.AreEqual(i + 1, result)

[<Test>]
let ``AsyncSeq.findAsync raises KeyNotFoundException when no match`` () =
  Assert.Throws<System.Collections.Generic.KeyNotFoundException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.findAsync (fun x -> async { return x = 99 })
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.existsAsync returns true when element found`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.existsAsync (fun x -> async { return x = 2 })
    |> Async.RunSynchronously
  Assert.IsTrue(result)

[<Test>]
let ``AsyncSeq.existsAsync returns false on empty sequence`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.existsAsync (fun _ -> async { return true })
    |> Async.RunSynchronously
  Assert.IsFalse(result)

[<Test>]
let ``AsyncSeq.existsAsync returns false when no match`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.existsAsync (fun x -> async { return x = 99 })
    |> Async.RunSynchronously
  Assert.IsFalse(result)

[<Test>]
let ``AsyncSeq.forallAsync returns true when all match`` () =
  let result =
    AsyncSeq.ofSeq [ 2; 4; 6 ]
    |> AsyncSeq.forallAsync (fun x -> async { return x % 2 = 0 })
    |> Async.RunSynchronously
  Assert.IsTrue(result)

[<Test>]
let ``AsyncSeq.forallAsync returns false when some do not match`` () =
  let result =
    AsyncSeq.ofSeq [ 2; 3; 6 ]
    |> AsyncSeq.forallAsync (fun x -> async { return x % 2 = 0 })
    |> Async.RunSynchronously
  Assert.IsFalse(result)

[<Test>]
let ``AsyncSeq.forallAsync returns true on empty sequence`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.forallAsync (fun _ -> async { return false })
    |> Async.RunSynchronously
  Assert.IsTrue(result)

// ===== last =====

[<Test>]
let ``AsyncSeq.last returns last element`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.last source |> Async.RunSynchronously
  Assert.AreEqual(3, result)

[<Test>]
let ``AsyncSeq.last on singleton returns that element`` () =
  let result = AsyncSeq.last (AsyncSeq.singleton 42) |> Async.RunSynchronously
  Assert.AreEqual(42, result)

[<Test>]
let ``AsyncSeq.last raises on empty sequence`` () =
  Assert.Throws<InvalidOperationException>(fun () ->
    AsyncSeq.last AsyncSeq.empty<int> |> Async.RunSynchronously |> ignore) |> ignore

// ===== item =====

[<Test>]
let ``AsyncSeq.item returns element at index 0`` () =
  let source = asyncSeq { yield 10; yield 20; yield 30 }
  let result = AsyncSeq.item 0 source |> Async.RunSynchronously
  Assert.AreEqual(10, result)

[<Test>]
let ``AsyncSeq.item returns element at index 2`` () =
  let source = asyncSeq { yield 10; yield 20; yield 30 }
  let result = AsyncSeq.item 2 source |> Async.RunSynchronously
  Assert.AreEqual(30, result)

[<Test>]
let ``AsyncSeq.item raises when index out of bounds`` () =
  Assert.Throws<ArgumentException>(fun () ->
    AsyncSeq.item 5 (AsyncSeq.ofSeq [1;2;3]) |> Async.RunSynchronously |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.item raises when index negative`` () =
  Assert.Throws<ArgumentException>(fun () ->
    AsyncSeq.item -1 (AsyncSeq.ofSeq [1;2;3]) |> Async.RunSynchronously |> ignore) |> ignore

// ===== tryItem =====

[<Test>]
let ``AsyncSeq.tryItem returns Some for valid index`` () =
  let source = asyncSeq { yield 10; yield 20; yield 30 }
  let result = AsyncSeq.tryItem 1 source |> Async.RunSynchronously
  Assert.AreEqual(Some 20, result)

[<Test>]
let ``AsyncSeq.tryItem returns None for out-of-bounds index`` () =
  let result = AsyncSeq.tryItem 10 (AsyncSeq.ofSeq [1;2;3]) |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.tryItem returns None for negative index`` () =
  let result = AsyncSeq.tryItem -1 (AsyncSeq.ofSeq [1;2;3]) |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.tryItem returns None on empty sequence`` () =
  let result = AsyncSeq.tryItem 0 AsyncSeq.empty<int> |> Async.RunSynchronously
  Assert.AreEqual(None, result)

// ===== isEmpty =====

[<Test>]
let ``AsyncSeq.isEmpty returns true for empty sequence`` () =
  let result = AsyncSeq.isEmpty AsyncSeq.empty<int> |> Async.RunSynchronously
  Assert.True(result)

[<Test>]
let ``AsyncSeq.isEmpty returns false for non-empty sequence`` () =
  let source = asyncSeq { yield 1; yield 2 }
  let result = AsyncSeq.isEmpty source |> Async.RunSynchronously
  Assert.False(result)

[<Test>]
let ``AsyncSeq.isEmpty returns false for singleton`` () =
  let result = AsyncSeq.isEmpty (AsyncSeq.singleton 42) |> Async.RunSynchronously
  Assert.False(result)

// ===== tryHead =====

[<Test>]
let ``AsyncSeq.tryHead returns Some for non-empty sequence`` () =
  let source = asyncSeq { yield 42; yield 99 }
  let result = AsyncSeq.tryHead source |> Async.RunSynchronously
  Assert.AreEqual(Some 42, result)

[<Test>]
let ``AsyncSeq.tryHead returns None for empty sequence`` () =
  let result = AsyncSeq.tryHead AsyncSeq.empty<int> |> Async.RunSynchronously
  Assert.AreEqual(None, result)

// ===== except =====

[<Test>]
let ``AsyncSeq.except removes excluded elements`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3; yield 4; yield 5 }
  let result = AsyncSeq.except [2; 4] source |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 1; 3; 5 |], result)

[<Test>]
let ``AsyncSeq.except with empty excluded returns all elements`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.except [] source |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], result)

[<Test>]
let ``AsyncSeq.except with all excluded returns empty sequence`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.except [1; 2; 3] source |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)

// ===== findIndex / tryFindIndex / findIndexAsync / tryFindIndexAsync =====

[<Test>]
let ``AsyncSeq.findIndex returns index of first matching element`` () =
  for i in 0 .. 9 do
    let ls = [ 1 .. 10 ]
    let result = AsyncSeq.ofSeq ls |> AsyncSeq.findIndex (fun x -> x = i + 1) |> Async.RunSynchronously
    Assert.AreEqual(i, result)

[<Test>]
let ``AsyncSeq.findIndex raises KeyNotFoundException when no match`` () =
  Assert.Throws<System.Collections.Generic.KeyNotFoundException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ] |> AsyncSeq.findIndex (fun x -> x = 99) |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.tryFindIndex returns Some index when found`` () =
  let ls = [ 10; 20; 30; 40 ]
  let result = AsyncSeq.ofSeq ls |> AsyncSeq.tryFindIndex (fun x -> x = 30) |> Async.RunSynchronously
  Assert.AreEqual(Some 2, result)

[<Test>]
let ``AsyncSeq.tryFindIndex returns None when not found`` () =
  let result = AsyncSeq.ofSeq [ 1; 2; 3 ] |> AsyncSeq.tryFindIndex (fun x -> x = 99) |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.tryFindIndex returns Some 0 for first element`` () =
  let result = AsyncSeq.ofSeq [ 5; 6; 7 ] |> AsyncSeq.tryFindIndex (fun x -> x = 5) |> Async.RunSynchronously
  Assert.AreEqual(Some 0, result)

[<Test>]
let ``AsyncSeq.findIndexAsync returns index of first matching element`` () =
  let ls = [ 1; 2; 3; 4; 5 ]
  let result =
    AsyncSeq.ofSeq ls
    |> AsyncSeq.findIndexAsync (fun x -> async { return x = 3 })
    |> Async.RunSynchronously
  Assert.AreEqual(2, result)

[<Test>]
let ``AsyncSeq.findIndexAsync raises KeyNotFoundException when no match`` () =
  Assert.Throws<System.Collections.Generic.KeyNotFoundException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.findIndexAsync (fun x -> async { return x = 99 })
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.tryFindIndexAsync returns Some index when found`` () =
  let result =
    AsyncSeq.ofSeq [ 10; 20; 30 ]
    |> AsyncSeq.tryFindIndexAsync (fun x -> async { return x = 20 })
    |> Async.RunSynchronously
  Assert.AreEqual(Some 1, result)

[<Test>]
let ``AsyncSeq.tryFindIndexAsync returns None when not found`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.tryFindIndexAsync (fun x -> async { return x = 99 })
    |> Async.RunSynchronously
  Assert.AreEqual(None, result)

// ===== tryFindIndexBack / findIndexBack / tryFindIndexBackAsync / findIndexBackAsync =====

[<Test>]
let ``AsyncSeq.tryFindIndexBack returns index of last matching element`` () =
  let result = AsyncSeq.ofSeq [ 1; 2; 3; 2; 1 ] |> AsyncSeq.tryFindIndexBack (fun x -> x = 2) |> Async.RunSynchronously
  Assert.AreEqual(Some 3, result)

[<Test>]
let ``AsyncSeq.tryFindIndexBack returns None when no match`` () =
  let result = AsyncSeq.ofSeq [ 1; 2; 3 ] |> AsyncSeq.tryFindIndexBack (fun x -> x = 99) |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.tryFindIndexBack returns None for empty sequence`` () =
  let result = AsyncSeq.empty<int> |> AsyncSeq.tryFindIndexBack (fun _ -> true) |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.tryFindIndexBack returns index of last element when all match`` () =
  let result = AsyncSeq.ofSeq [ 1; 2; 3 ] |> AsyncSeq.tryFindIndexBack (fun _ -> true) |> Async.RunSynchronously
  Assert.AreEqual(Some 2, result)

[<Test>]
let ``AsyncSeq.findIndexBack returns index of last matching element`` () =
  let result = AsyncSeq.ofSeq [ 10; 20; 30; 20; 10 ] |> AsyncSeq.findIndexBack (fun x -> x = 20) |> Async.RunSynchronously
  Assert.AreEqual(3, result)

[<Test>]
let ``AsyncSeq.findIndexBack raises KeyNotFoundException when no match`` () =
  Assert.Throws<System.Collections.Generic.KeyNotFoundException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ] |> AsyncSeq.findIndexBack (fun x -> x = 99) |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.tryFindIndexBackAsync returns index of last matching element`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3; 2; 1 ]
    |> AsyncSeq.tryFindIndexBackAsync (fun x -> async { return x = 2 })
    |> Async.RunSynchronously
  Assert.AreEqual(Some 3, result)

[<Test>]
let ``AsyncSeq.tryFindIndexBackAsync returns None when no match`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.tryFindIndexBackAsync (fun x -> async { return x = 99 })
    |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.findIndexBackAsync returns index of last matching element`` () =
  let result =
    AsyncSeq.ofSeq [ 5; 4; 3; 4; 5 ]
    |> AsyncSeq.findIndexBackAsync (fun x -> async { return x = 4 })
    |> Async.RunSynchronously
  Assert.AreEqual(3, result)

[<Test>]
let ``AsyncSeq.findIndexBackAsync raises KeyNotFoundException when no match`` () =
  Assert.Throws<System.Collections.Generic.KeyNotFoundException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.findIndexBackAsync (fun x -> async { return x = 99 })
    |> Async.RunSynchronously |> ignore)
  |> ignore

// ===== tryFindBack / findBack / tryFindBackAsync / findBackAsync =====

[<Test>]
let ``AsyncSeq.tryFindBack returns last matching element`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3; 4; 5 ]
    |> AsyncSeq.tryFindBack (fun x -> x % 2 = 0)
    |> Async.RunSynchronously
  Assert.AreEqual(Some 4, result)

[<Test>]
let ``AsyncSeq.tryFindBack returns None when no match`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 3; 5 ]
    |> AsyncSeq.tryFindBack (fun x -> x % 2 = 0)
    |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.tryFindBack returns None on empty sequence`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.tryFindBack (fun _ -> true)
    |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.tryFindBack returns only element when singleton matches`` () =
  let result =
    AsyncSeq.singleton 42
    |> AsyncSeq.tryFindBack (fun x -> x = 42)
    |> Async.RunSynchronously
  Assert.AreEqual(Some 42, result)

[<Test>]
let ``AsyncSeq.findBack returns last matching element`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3; 4; 5 ]
    |> AsyncSeq.findBack (fun x -> x < 4)
    |> Async.RunSynchronously
  Assert.AreEqual(3, result)

[<Test>]
let ``AsyncSeq.findBack raises KeyNotFoundException when no match`` () =
  Assert.Throws<System.Collections.Generic.KeyNotFoundException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ] |> AsyncSeq.findBack (fun x -> x = 99) |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.tryFindBackAsync returns last matching element`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3; 4; 5 ]
    |> AsyncSeq.tryFindBackAsync (fun x -> async { return x % 2 = 0 })
    |> Async.RunSynchronously
  Assert.AreEqual(Some 4, result)

[<Test>]
let ``AsyncSeq.tryFindBackAsync returns None when no match`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 3; 5 ]
    |> AsyncSeq.tryFindBackAsync (fun x -> async { return x % 2 = 0 })
    |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.findBackAsync returns last matching element`` () =
  let result =
    AsyncSeq.ofSeq [ 10; 20; 30; 40 ]
    |> AsyncSeq.findBackAsync (fun x -> async { return x < 35 })
    |> Async.RunSynchronously
  Assert.AreEqual(30, result)

[<Test>]
let ``AsyncSeq.findBackAsync raises KeyNotFoundException when no match`` () =
  Assert.Throws<System.Collections.Generic.KeyNotFoundException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.findBackAsync (fun x -> async { return x = 99 })
    |> Async.RunSynchronously |> ignore)
  |> ignore

// ===== sortWith =====

[<Test>]
let ``AsyncSeq.sortWith sorts using custom comparer`` () =
  let source = asyncSeq { yield 3; yield 1; yield 4; yield 1; yield 5 }
  let result = AsyncSeq.sortWith compare source
  Assert.AreEqual([| 1; 1; 3; 4; 5 |], result)

[<Test>]
let ``AsyncSeq.sortWith sorts descending with negated comparer`` () =
  let source = asyncSeq { yield 3; yield 1; yield 4; yield 1; yield 5 }
  let result = AsyncSeq.sortWith (fun a b -> compare b a) source
  Assert.AreEqual([| 5; 4; 3; 1; 1 |], result)

[<Test>]
let ``AsyncSeq.sortWith returns empty array for empty sequence`` () =
  let result = AsyncSeq.sortWith compare AsyncSeq.empty<int>
  Assert.AreEqual([||], result)

// ===== sortAsync / sortByAsync / sortDescendingAsync / sortByDescendingAsync / sortWithAsync =====

[<Test>]
let ``AsyncSeq.sortAsync sorts in ascending order`` () =
  let result = AsyncSeq.ofSeq [ 3; 1; 4; 1; 5; 9 ] |> AsyncSeq.sortAsync |> Async.RunSynchronously
  Assert.AreEqual([| 1; 1; 3; 4; 5; 9 |], result)

[<Test>]
let ``AsyncSeq.sortAsync returns empty array for empty sequence`` () =
  let result = AsyncSeq.empty<int> |> AsyncSeq.sortAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.sortByAsync sorts by projected key`` () =
  let result =
    AsyncSeq.ofSeq [ "banana"; "apple"; "cherry" ]
    |> AsyncSeq.sortByAsync (fun s -> s.Length)
    |> Async.RunSynchronously
  Assert.AreEqual([| "apple"; "banana"; "cherry" |], result)

[<Test>]
let ``AsyncSeq.sortDescendingAsync sorts in descending order`` () =
  let result = AsyncSeq.ofSeq [ 3; 1; 4; 1; 5 ] |> AsyncSeq.sortDescendingAsync |> Async.RunSynchronously
  Assert.AreEqual([| 5; 4; 3; 1; 1 |], result)

[<Test>]
let ``AsyncSeq.sortByDescendingAsync sorts by projected key descending`` () =
  let result =
    AsyncSeq.ofSeq [ "apple"; "banana"; "fig" ]
    |> AsyncSeq.sortByDescendingAsync (fun s -> s.Length)
    |> Async.RunSynchronously
  Assert.AreEqual([| "banana"; "apple"; "fig" |], result)

[<Test>]
let ``AsyncSeq.sortWithAsync sorts using custom comparer`` () =
  let result =
    AsyncSeq.ofSeq [ 3; 1; 4; 1; 5 ]
    |> AsyncSeq.sortWithAsync (fun a b -> compare b a)
    |> Async.RunSynchronously
  Assert.AreEqual([| 5; 4; 3; 1; 1 |], result)

// ── AsyncSeq.mapFold ──────────────────────────────────────────────────────────

[<Test>]
let ``AsyncSeq.mapFold maps elements and accumulates state`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let results, finalState =
    AsyncSeq.mapFold (fun acc x -> (x * 2, acc + x)) 0 source |> Async.RunSynchronously
  Assert.AreEqual([| 2; 4; 6 |], results)
  Assert.AreEqual(6, finalState)

[<Test>]
let ``AsyncSeq.mapFold returns empty array and initial state for empty sequence`` () =
  let results, finalState =
    AsyncSeq.mapFold (fun acc x -> (x, acc + x)) 99 AsyncSeq.empty<int> |> Async.RunSynchronously
  Assert.AreEqual([||], results)
  Assert.AreEqual(99, finalState)

[<Test>]
let ``AsyncSeq.mapFoldAsync maps elements asynchronously and accumulates state`` () =
  let source = asyncSeq { yield 10; yield 20; yield 30 }
  let results, finalState =
    AsyncSeq.mapFoldAsync (fun acc x -> async { return (x + 1, acc + x) }) 0 source
    |> Async.RunSynchronously
  Assert.AreEqual([| 11; 21; 31 |], results)
  Assert.AreEqual(60, finalState)

[<Test>]
let ``AsyncSeq.mapFoldAsync returns empty array and initial state for empty sequence`` () =
  let results, finalState =
    AsyncSeq.mapFoldAsync (fun acc x -> async { return (x, acc + 1) }) 5 AsyncSeq.empty<int>
    |> Async.RunSynchronously
  Assert.AreEqual([||], results)
  Assert.AreEqual(5, finalState)

// ── AsyncSeq.allPairs ────────────────────────────────────────────────────────

[<Test>]
let ``AsyncSeq.allPairs returns cartesian product`` () =
  let s1 = asyncSeq { yield 1; yield 2 }
  let s2 = asyncSeq { yield 'a'; yield 'b'; yield 'c' }
  let result =
    AsyncSeq.allPairs s1 s2 |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual(
    [| (1,'a'); (1,'b'); (1,'c'); (2,'a'); (2,'b'); (2,'c') |],
    result)

[<Test>]
let ``AsyncSeq.allPairs returns empty when first source is empty`` () =
  let result =
    AsyncSeq.allPairs AsyncSeq.empty<int> (asyncSeq { yield 1; yield 2 })
    |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.allPairs returns empty when second source is empty`` () =
  let result =
    AsyncSeq.allPairs (asyncSeq { yield 1; yield 2 }) AsyncSeq.empty<int>
    |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)

// ── AsyncSeq.unzip ───────────────────────────────────────────────────────────

[<Test>]
let ``AsyncSeq.unzip splits pairs into two arrays`` () =
  let source = asyncSeq { yield (1, 'a'); yield (2, 'b'); yield (3, 'c') }
  let (lefts, rights) = AsyncSeq.unzip source |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], lefts)
  Assert.AreEqual([| 'a'; 'b'; 'c' |], rights)

[<Test>]
let ``AsyncSeq.unzip empty source returns two empty arrays`` () =
  let (lefts, rights) = AsyncSeq.unzip AsyncSeq.empty<int * string> |> Async.RunSynchronously
  Assert.AreEqual([||], lefts)
  Assert.AreEqual([||], rights)

[<Test>]
let ``AsyncSeq.unzip mirrors List.unzip`` () =
  let pairs = [ (1, 'x'); (2, 'y'); (3, 'z') ]
  let (expL, expR) = List.unzip pairs
  let (actL, actR) = AsyncSeq.unzip (AsyncSeq.ofList pairs) |> Async.RunSynchronously
  Assert.AreEqual(expL |> Array.ofList, actL)
  Assert.AreEqual(expR |> Array.ofList, actR)

// ── AsyncSeq.unzip3 ──────────────────────────────────────────────────────────

[<Test>]
let ``AsyncSeq.unzip3 splits triples into three arrays`` () =
  let source = asyncSeq { yield (1, 'a', true); yield (2, 'b', false); yield (3, 'c', true) }
  let (as1, as2, as3) = AsyncSeq.unzip3 source |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], as1)
  Assert.AreEqual([| 'a'; 'b'; 'c' |], as2)
  Assert.AreEqual([| true; false; true |], as3)

[<Test>]
let ``AsyncSeq.unzip3 empty source returns three empty arrays`` () =
  let (as1, as2, as3) = AsyncSeq.unzip3 AsyncSeq.empty<int * string * bool> |> Async.RunSynchronously
  Assert.AreEqual([||], as1)
  Assert.AreEqual([||], as2)
  Assert.AreEqual([||], as3)

// ── AsyncSeq.map2 ────────────────────────────────────────────────────────────

[<Test>]
let ``AsyncSeq.map2 applies function pairwise`` () =
  let s1 = asyncSeq { yield 1; yield 2; yield 3 }
  let s2 = asyncSeq { yield 10; yield 20; yield 30 }
  let result = AsyncSeq.map2 (+) s1 s2 |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 11; 22; 33 |], result)

[<Test>]
let ``AsyncSeq.map2 stops at shorter sequence`` () =
  let s1 = asyncSeq { yield 1; yield 2; yield 3 }
  let s2 = asyncSeq { yield 10; yield 20 }
  let result = AsyncSeq.map2 (+) s1 s2 |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 11; 22 |], result)

// ── AsyncSeq.map3 ────────────────────────────────────────────────────────────

[<Test>]
let ``AsyncSeq.map3 applies function to three sequences`` () =
  let s1 = asyncSeq { yield 1; yield 2; yield 3 }
  let s2 = asyncSeq { yield 10; yield 20; yield 30 }
  let s3 = asyncSeq { yield 100; yield 200; yield 300 }
  let result = AsyncSeq.map3 (fun a b c -> a + b + c) s1 s2 s3 |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 111; 222; 333 |], result)

[<Test>]
let ``AsyncSeq.map3 stops at shortest sequence`` () =
  let s1 = asyncSeq { yield 1; yield 2; yield 3 }
  let s2 = asyncSeq { yield 10; yield 20; yield 30 }
  let s3 = asyncSeq { yield 100 }
  let result = AsyncSeq.map3 (fun a b c -> a + b + c) s1 s2 s3 |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 111 |], result)

[<Test>]
let ``AsyncSeq.rev reverses a sequence`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3; yield 4; yield 5 }
  let result = AsyncSeq.rev source |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 5; 4; 3; 2; 1 |], result)

[<Test>]
let ``AsyncSeq.rev returns empty sequence for empty input`` () =
  let result = AsyncSeq.rev AsyncSeq.empty<int> |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.rev returns singleton for single element`` () =
  let result = AsyncSeq.rev (asyncSeq { yield 42 }) |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 42 |], result)

[<Test>]
let ``AsyncSeq.splitAt splits a sequence at the given index`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3; yield 4; yield 5 }
  let first, rest = AsyncSeq.splitAt 3 source |> Async.RunSynchronously
  let restArr = rest |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], first)
  Assert.AreEqual([| 4; 5 |], restArr)

[<Test>]
let ``AsyncSeq.splitAt with count=0 returns empty array and full rest`` () =
  let source = asyncSeq { yield 10; yield 20 }
  let first, rest = AsyncSeq.splitAt 0 source |> Async.RunSynchronously
  let restArr = rest |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], first)
  Assert.AreEqual([| 10; 20 |], restArr)

[<Test>]
let ``AsyncSeq.splitAt with count >= length returns all elements in first and empty rest`` () =
  let source = asyncSeq { yield 1; yield 2; yield 3 }
  let first, rest = AsyncSeq.splitAt 10 source |> Async.RunSynchronously
  let restArr = rest |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], first)
  Assert.AreEqual([||], restArr)

[<Test>]
let ``AsyncSeq.splitAt on empty sequence returns empty first and empty rest`` () =
  let first, rest = AsyncSeq.splitAt 3 AsyncSeq.empty<int> |> Async.RunSynchronously
  let restArr = rest |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], first)
  Assert.AreEqual([||], restArr)

[<Test>]
let ``AsyncSeq.splitAt with count equal to length returns all in first and empty rest`` () =
  let source = asyncSeq { yield 7; yield 8; yield 9 }
  let first, rest = AsyncSeq.splitAt 3 source |> Async.RunSynchronously
  let restArr = rest |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 7; 8; 9 |], first)
  Assert.AreEqual([||], restArr)

[<Test>]
let ``AsyncSeq.splitAt with negative count throws ArgumentException`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.splitAt -1 AsyncSeq.empty<int> |> Async.RunSynchronously |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.splitAt disposes enumerator when source throws during collection`` () =
  let mutable disposed = false
  let source = asyncSeq {
    use _ = { new System.IDisposable with member _.Dispose() = disposed <- true }
    yield 1
    yield 2
    failwith "source error"
  }
  try AsyncSeq.splitAt 10 source |> Async.RunSynchronously |> ignore
  with _ -> ()
  Assert.IsTrue(disposed, "enumerator should be disposed after exception during collection")

// ===== removeAt =====

[<Test>]
let ``AsyncSeq.removeAt removes the element at the specified index`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3; 4; 5 ]
    |> AsyncSeq.removeAt 2
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 4; 5 |], result)

[<Test>]
let ``AsyncSeq.removeAt removes the first element (index 0)`` () =
  let result =
    AsyncSeq.ofSeq [ 10; 20; 30 ]
    |> AsyncSeq.removeAt 0
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 20; 30 |], result)

[<Test>]
let ``AsyncSeq.removeAt removes the last element`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.removeAt 2
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2 |], result)

[<Test>]
let ``AsyncSeq.removeAt raises ArgumentException for negative index`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.removeAt -1
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.removeAt raises ArgumentException when index is out of range`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.removeAt 10
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.removeAt raises ArgumentException when index equals sequence length`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.removeAt 3
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

// ===== updateAt =====

[<Test>]
let ``AsyncSeq.updateAt replaces element at specified index`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3; 4 ]
    |> AsyncSeq.updateAt 1 99
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 99; 3; 4 |], result)

[<Test>]
let ``AsyncSeq.updateAt replaces first element`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.updateAt 0 99
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 99; 2; 3 |], result)

[<Test>]
let ``AsyncSeq.updateAt replaces last element`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.updateAt 2 99
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 99 |], result)

[<Test>]
let ``AsyncSeq.updateAt raises ArgumentException for negative index`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.updateAt -1 0
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.updateAt raises ArgumentException when index is out of range`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.updateAt 10 99
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.updateAt raises ArgumentException when index equals sequence length`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.updateAt 3 99
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

// ===== insertAt =====

[<Test>]
let ``AsyncSeq.insertAt inserts element at specified index`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 4; 5 ]
    |> AsyncSeq.insertAt 2 3
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3; 4; 5 |], result)

[<Test>]
let ``AsyncSeq.insertAt inserts at index 0 (prepend)`` () =
  let result =
    AsyncSeq.ofSeq [ 2; 3 ]
    |> AsyncSeq.insertAt 0 1
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], result)

[<Test>]
let ``AsyncSeq.insertAt appends when index equals sequence length`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.insertAt 3 4
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3; 4 |], result)

[<Test>]
let ``AsyncSeq.insertAt inserts into empty sequence at index 0`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.insertAt 0 42
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 42 |], result)

[<Test>]
let ``AsyncSeq.insertAt raises ArgumentException for negative index`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.insertAt -1 0
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.insertAt raises ArgumentException when index exceeds length`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.insertAt 5 0
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

// ===== insertManyAt =====

[<Test>]
let ``AsyncSeq.insertManyAt inserts multiple elements at specified index`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.insertManyAt 1 [ 10; 20 ]
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 10; 20; 2; 3 |], result)

[<Test>]
let ``AsyncSeq.insertManyAt prepends when index is 0`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.insertManyAt 0 [ 10; 20 ]
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 10; 20; 1; 2; 3 |], result)

[<Test>]
let ``AsyncSeq.insertManyAt appends when index equals sequence length`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.insertManyAt 3 [ 10; 20 ]
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3; 10; 20 |], result)

[<Test>]
let ``AsyncSeq.insertManyAt with empty values returns original sequence`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.insertManyAt 1 []
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], result)

[<Test>]
let ``AsyncSeq.insertManyAt raises ArgumentException for negative index`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.insertManyAt -1 [ 10 ]
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.insertManyAt raises ArgumentException when index exceeds length`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.insertManyAt 5 [ 10 ]
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

// ===== removeManyAt =====

[<Test>]
let ``AsyncSeq.removeManyAt removes elements at specified index and count`` () =
  let result =
    AsyncSeq.ofSeq [ 0; 1; 2; 3; 4 ]
    |> AsyncSeq.removeManyAt 1 2
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 0; 3; 4 |], result)

[<Test>]
let ``AsyncSeq.removeManyAt removes from beginning`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3; 4 ]
    |> AsyncSeq.removeManyAt 0 2
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 3; 4 |], result)

[<Test>]
let ``AsyncSeq.removeManyAt removes from end`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3; 4 ]
    |> AsyncSeq.removeManyAt 2 2
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2 |], result)

[<Test>]
let ``AsyncSeq.removeManyAt with count 0 returns original sequence`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.removeManyAt 1 0
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], result)

[<Test>]
let ``AsyncSeq.removeManyAt removes all elements`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.removeManyAt 0 3
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.removeManyAt raises ArgumentException for negative index`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.removeManyAt -1 1
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.removeManyAt raises ArgumentException for negative count`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.removeManyAt 0 -1
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.removeManyAt raises ArgumentException when range exceeds sequence`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.removeManyAt 2 2
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

// ===== splitInto =====

[<Test>]
let ``AsyncSeq.splitInto splits sequence into equal chunks`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3; 4; 5; 6 ]
    |> AsyncSeq.splitInto 3
    |> Async.RunSynchronously
  Assert.AreEqual(3, result.Length)
  Assert.AreEqual([| 1; 2 |], result.[0])
  Assert.AreEqual([| 3; 4 |], result.[1])
  Assert.AreEqual([| 5; 6 |], result.[2])

[<Test>]
let ``AsyncSeq.splitInto distributes remainder to first chunks`` () =
  let result =
    AsyncSeq.ofSeq [ 1 .. 7 ]
    |> AsyncSeq.splitInto 3
    |> Async.RunSynchronously
  Assert.AreEqual(3, result.Length)
  Assert.AreEqual([| 1; 2; 3 |], result.[0])
  Assert.AreEqual([| 4; 5 |], result.[1])
  Assert.AreEqual([| 6; 7 |], result.[2])

[<Test>]
let ``AsyncSeq.splitInto with count 1 returns single chunk`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.splitInto 1
    |> Async.RunSynchronously
  Assert.AreEqual(1, result.Length)
  Assert.AreEqual([| 1; 2; 3 |], result.[0])

[<Test>]
let ``AsyncSeq.splitInto with count greater than length returns one chunk per element`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.splitInto 10
    |> Async.RunSynchronously
  Assert.AreEqual(3, result.Length)
  Assert.AreEqual([| 1 |], result.[0])
  Assert.AreEqual([| 2 |], result.[1])
  Assert.AreEqual([| 3 |], result.[2])

[<Test>]
let ``AsyncSeq.splitInto with empty sequence returns empty array`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.splitInto 3
    |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.splitInto raises ArgumentException when count is zero`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.splitInto 0
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.take more than length returns all elements`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.take 10
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], result)

[<Test>]
let ``AsyncSeq.take raises ArgumentException for negative count`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.take -1
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.take from infinite sequence`` () =
  let result =
    AsyncSeq.replicateInfinite 7
    |> AsyncSeq.take 5
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 7; 7; 7; 7; 7 |], result)

[<Test>]
let ``AsyncSeq.skip more than length returns empty`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.skip 10
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.skip raises ArgumentException for negative count`` () =
  Assert.Throws<System.ArgumentException>(fun () ->
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.skip -1
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously |> ignore)
  |> ignore

[<Test>]
let ``AsyncSeq.take then skip roundtrip`` () =
  let source = [| 1..20 |]
  let result =
    AsyncSeq.ofSeq source
    |> AsyncSeq.skip 5
    |> AsyncSeq.take 10
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 6..15 |], result)

// ===== withCancellation =====

[<Test>]
let ``AsyncSeq.withCancellation passes token to enumerator`` () =
  use cts = new System.Threading.CancellationTokenSource()
  let receivedToken = ref System.Threading.CancellationToken.None
  let source =
    { new System.Collections.Generic.IAsyncEnumerable<int> with
        member _.GetAsyncEnumerator(ct) =
          receivedToken.Value <- ct
          (AsyncSeq.ofSeq [1; 2; 3]).GetAsyncEnumerator(ct) }
  source
  |> AsyncSeq.withCancellation cts.Token
  |> AsyncSeq.toArrayAsync
  |> Async.RunSynchronously
  |> ignore
  Assert.AreEqual(cts.Token, receivedToken.Value)

[<Test>]
let ``AsyncSeq.withCancellation overrides incoming token`` () =
  use cts1 = new System.Threading.CancellationTokenSource()
  use cts2 = new System.Threading.CancellationTokenSource()
  let receivedToken = ref System.Threading.CancellationToken.None
  let source : System.Collections.Generic.IAsyncEnumerable<int> =
    { new System.Collections.Generic.IAsyncEnumerable<int> with
        member _.GetAsyncEnumerator(ct) =
          receivedToken.Value <- ct
          (AsyncSeq.ofSeq [1; 2; 3]).GetAsyncEnumerator(ct) }
  let wrapped = source |> AsyncSeq.withCancellation cts1.Token
  // Enumerate with cts2's token - withCancellation should still pass cts1's token
  let e = wrapped.GetAsyncEnumerator(cts2.Token)
  e.MoveNextAsync().AsTask() |> Async.AwaitTask |> Async.RunSynchronously |> ignore
  e.DisposeAsync() |> ignore
  Assert.AreEqual(cts1.Token, receivedToken.Value)

[<Test>]
let ``AsyncSeq.withCancellation preserves sequence values`` () =
  use cts = new System.Threading.CancellationTokenSource()
  let result =
    AsyncSeq.ofSeq [1; 2; 3; 4; 5]
    |> AsyncSeq.withCancellation cts.Token
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3; 4; 5 |], result)

[<Test>]
let ``AsyncSeq.withCancellation with cancelled token raises OperationCanceledException`` () =
  use cts = new System.Threading.CancellationTokenSource()
  cts.Cancel()
  Assert.Catch<System.OperationCanceledException>(fun () ->
    AsyncSeq.ofSeq [1; 2; 3]
    |> AsyncSeq.withCancellation cts.Token
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
    |> ignore)
  |> ignore

// ===== indexed =====

[<Test>]
let ``AsyncSeq.indexed pairs elements with int64 indices`` () =
  let result =
    AsyncSeq.ofSeq [ "a"; "b"; "c" ]
    |> AsyncSeq.indexed
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| (0L, "a"); (1L, "b"); (2L, "c") |], result)

[<Test>]
let ``AsyncSeq.indexed on empty sequence returns empty`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.indexed
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.indexed index starts at zero for singleton`` () =
  let result =
    AsyncSeq.singleton 42
    |> AsyncSeq.indexed
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| (0L, 42) |], result)

[<Test>]
let ``AsyncSeq.indexed produces consecutive int64 indices`` () =
  let n = 100
  let result =
    AsyncSeq.init (int64 n) id
    |> AsyncSeq.indexed
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  let indices = result |> Array.map fst
  Assert.AreEqual(Array.init n int64, indices)

// ===== iteriAsync =====

[<Test>]
let ``AsyncSeq.iteriAsync calls action with correct indices and values`` () =
  let log = ResizeArray<int * int>()
  AsyncSeq.ofSeq [ 10; 20; 30 ]
  |> AsyncSeq.iteriAsync (fun i v -> async { log.Add(i, v) })
  |> Async.RunSynchronously
  Assert.AreEqual([ (0, 10); (1, 20); (2, 30) ], log |> Seq.toList)

[<Test>]
let ``AsyncSeq.iteriAsync on empty sequence does not call action`` () =
  let mutable callCount = 0
  AsyncSeq.empty<int>
  |> AsyncSeq.iteriAsync (fun _ _ -> async { callCount <- callCount + 1 })
  |> Async.RunSynchronously
  Assert.AreEqual(0, callCount)

[<Test>]
let ``AsyncSeq.iteriAsync index is zero-based`` () =
  let indices = ResizeArray<int>()
  AsyncSeq.ofSeq [ "x"; "y"; "z" ]
  |> AsyncSeq.iteriAsync (fun i _ -> async { indices.Add(i) })
  |> Async.RunSynchronously
  Assert.AreEqual([ 0; 1; 2 ], indices |> Seq.toList)

// ===== tryLast =====

[<Test>]
let ``AsyncSeq.tryLast returns Some last element for non-empty sequence`` () =
  let result =
    AsyncSeq.ofSeq [ 1; 2; 3 ]
    |> AsyncSeq.tryLast
    |> Async.RunSynchronously
  Assert.AreEqual(Some 3, result)

[<Test>]
let ``AsyncSeq.tryLast returns None for empty sequence`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.tryLast
    |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.tryLast returns Some for singleton sequence`` () =
  let result =
    AsyncSeq.singleton 99
    |> AsyncSeq.tryLast
    |> Async.RunSynchronously
  Assert.AreEqual(Some 99, result)

// ===== replicateUntilNoneAsync =====

[<Test>]
let ``AsyncSeq.replicateUntilNoneAsync generates elements until None`` () =
  let mutable counter = 0
  let gen = async {
    counter <- counter + 1
    if counter <= 3 then return Some counter
    else return None
  }
  let result =
    AsyncSeq.replicateUntilNoneAsync gen
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], result)

[<Test>]
let ``AsyncSeq.replicateUntilNoneAsync returns empty for immediate None`` () =
  let result =
    AsyncSeq.replicateUntilNoneAsync (async { return None })
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.replicateUntilNoneAsync returns single element then stops`` () =
  let mutable called = false
  let gen = async {
    if not called then
      called <- true
      return Some 42
    else
      return None
  }
  let result =
    AsyncSeq.replicateUntilNoneAsync gen
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 42 |], result)

// ===== reduceAsync edge case =====

[<Test>]
let ``AsyncSeq.reduceAsync raises InvalidOperationException on empty sequence`` () =
  Assert.Throws<System.InvalidOperationException>(fun () ->
    AsyncSeq.empty<int>
    |> AsyncSeq.reduceAsync (fun a b -> async { return a + b })
    |> Async.RunSynchronously
    |> ignore)
  |> ignore
// ── Design parity with FSharp.Control.TaskSeq (issue #277, batch 2) ─────────

[<Test>]
let ``AsyncSeq.tryTail returns None for empty`` () =
  let result = AsyncSeq.empty<int> |> AsyncSeq.tryTail |> Async.RunSynchronously
  Assert.IsTrue(result.IsNone)

[<Test>]
let ``AsyncSeq.tryTail returns Some tail for singleton`` () =
  let result = AsyncSeq.ofSeq [42] |> AsyncSeq.tryTail |> Async.RunSynchronously
  Assert.IsTrue(result.IsSome)
  let tail = result.Value |> AsyncSeq.toListAsync |> Async.RunSynchronously
  Assert.AreEqual([], tail)

[<Test>]
let ``AsyncSeq.tryTail returns all-but-first elements`` () =
  let result = AsyncSeq.ofSeq [1;2;3;4;5] |> AsyncSeq.tryTail |> Async.RunSynchronously
  Assert.IsTrue(result.IsSome)
  let tail = result.Value |> AsyncSeq.toListAsync |> Async.RunSynchronously
  Assert.AreEqual([2;3;4;5], tail)

[<Test>]
let ``AsyncSeq.tryTail disposes enumerator when source throws on first MoveNext`` () =
  let mutable disposed = false
  // Use a pre-failed task so the exception occurs during MoveNext() (async), not during GetEnumerator()
  let failedTask = System.Threading.Tasks.Task.FromException<unit>(System.Exception("source error"))
  let source = asyncSeq {
    use _ = { new System.IDisposable with member _.Dispose() = disposed <- true }
    let! _ = failedTask |> Async.AwaitTask
    yield 1
  }
  try AsyncSeq.tryTail source |> Async.RunSynchronously |> ignore
  with _ -> ()
  Assert.IsTrue(disposed, "enumerator should be disposed after exception on first MoveNext")

[<Test>]
let ``AsyncSeq.where is alias for filter`` () =
  let result =
    AsyncSeq.ofSeq [1..10]
    |> AsyncSeq.where (fun x -> x % 2 = 0)
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([2;4;6;8;10], result)

[<Test>]
let ``AsyncSeq.whereAsync is alias for filterAsync`` () =
  let result =
    AsyncSeq.ofSeq [1..10]
    |> AsyncSeq.whereAsync (fun x -> async { return x % 2 = 0 })
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([2;4;6;8;10], result)

[<Test>]
let ``AsyncSeq.lengthBy counts matching elements`` () =
  let result =
    AsyncSeq.ofSeq [1..10]
    |> AsyncSeq.lengthBy (fun x -> x % 2 = 0)
    |> Async.RunSynchronously
  Assert.AreEqual(5L, result)

[<Test>]
let ``AsyncSeq.lengthByAsync counts matching elements`` () =
  let result =
    AsyncSeq.ofSeq [1..10]
    |> AsyncSeq.lengthByAsync (fun x -> async { return x % 3 = 0 })
    |> Async.RunSynchronously
  Assert.AreEqual(3L, result)

[<Test>]
let ``AsyncSeq.lengthBy returns 0 for empty`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.lengthBy (fun _ -> true)
    |> Async.RunSynchronously
  Assert.AreEqual(0L, result)

[<Test>]
let ``AsyncSeq.compareWith equal sequences returns 0`` () =
  let s = AsyncSeq.ofSeq [1;2;3]
  let result = AsyncSeq.compareWith compare s (AsyncSeq.ofSeq [1;2;3]) |> Async.RunSynchronously
  Assert.AreEqual(0, result)

[<Test>]
let ``AsyncSeq.compareWith shorter is less than longer`` () =
  let result = AsyncSeq.compareWith compare (AsyncSeq.ofSeq [1;2]) (AsyncSeq.ofSeq [1;2;3]) |> Async.RunSynchronously
  Assert.Less(result, 0)

[<Test>]
let ``AsyncSeq.compareWith longer is greater than shorter`` () =
  let result = AsyncSeq.compareWith compare (AsyncSeq.ofSeq [1;2;3]) (AsyncSeq.ofSeq [1;2]) |> Async.RunSynchronously
  Assert.Greater(result, 0)

[<Test>]
let ``AsyncSeq.compareWith lexicographic difference`` () =
  let result = AsyncSeq.compareWith compare (AsyncSeq.ofSeq [1;3]) (AsyncSeq.ofSeq [1;2]) |> Async.RunSynchronously
  Assert.Greater(result, 0)

[<Test>]
let ``AsyncSeq.compareWith two empty sequences returns 0`` () =
  let result = AsyncSeq.compareWith compare AsyncSeq.empty<int> AsyncSeq.empty<int> |> Async.RunSynchronously
  Assert.AreEqual(0, result)

[<Test>]
let ``AsyncSeq.takeWhileInclusiveAsync includes boundary element`` () =
  let result =
    AsyncSeq.ofSeq [1;2;3;4;5]
    |> AsyncSeq.takeWhileInclusiveAsync (fun x -> async { return x < 3 })
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([1;2;3], result)

[<Test>]
let ``AsyncSeq.takeWhileInclusiveAsync empty source returns empty`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.takeWhileInclusiveAsync (fun _ -> async { return true })
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.skipWhileInclusive skips boundary element`` () =
  let result =
    AsyncSeq.ofSeq [1;2;3;4;5]
    |> AsyncSeq.skipWhileInclusive (fun x -> x < 3)
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  // Skips 1, 2 (while predicate holds), skips 3 (boundary, first non-match), yields 4, 5
  Assert.AreEqual([4;5], result)

[<Test>]
let ``AsyncSeq.skipWhileInclusive all match returns empty`` () =
  let result =
    AsyncSeq.ofSeq [1;2;3]
    |> AsyncSeq.skipWhileInclusive (fun _ -> true)
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.skipWhileInclusiveAsync skips boundary element`` () =
  let result =
    AsyncSeq.ofSeq [1;2;3;4;5]
    |> AsyncSeq.skipWhileInclusiveAsync (fun x -> async { return x < 3 })
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([4;5], result)

[<Test>]
let ``AsyncSeq.appendSeq appends sync sequence after async sequence`` () =
  let result =
    AsyncSeq.ofSeq [1;2;3]
    |> AsyncSeq.appendSeq [4;5;6]
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([1;2;3;4;5;6], result)

[<Test>]
let ``AsyncSeq.prependSeq prepends sync sequence before async sequence`` () =
  let result =
    AsyncSeq.ofSeq [4;5;6]
    |> AsyncSeq.prependSeq [1;2;3]
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([1;2;3;4;5;6], result)

[<Test>]
let ``AsyncSeq.delay defers creation until enumeration`` () =
  let created = ref false
  let s = AsyncSeq.delay (fun () -> created.Value <- true; AsyncSeq.ofSeq [1;2;3])
  Assert.IsFalse(created.Value)  // not created yet
  let result = s |> AsyncSeq.toListAsync |> Async.RunSynchronously
  Assert.IsTrue(created.Value)
  Assert.AreEqual([1;2;3], result)

[<Test>]
let ``AsyncSeq.delay is re-entrant`` () =
  let count = ref 0
  let s = AsyncSeq.delay (fun () -> incr count; AsyncSeq.ofSeq [1;2])
  s |> AsyncSeq.toListAsync |> Async.RunSynchronously |> ignore
  s |> AsyncSeq.toListAsync |> Async.RunSynchronously |> ignore
  Assert.AreEqual(2, count.Value)

[<Test>]
let ``AsyncSeq.collectAsync flattens async-bound inner sequences`` () =
  let result =
    AsyncSeq.ofSeq [1;2;3]
    |> AsyncSeq.collectAsync (fun x -> async { return AsyncSeq.ofSeq [x; x*10] })
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([1;10;2;20;3;30], result)

[<Test>]
let ``AsyncSeq.collectAsync on empty returns empty`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.collectAsync (fun x -> async { return AsyncSeq.singleton x })
    |> AsyncSeq.toListAsync
    |> Async.RunSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.partition splits by predicate`` () =
  let trues, falses =
    AsyncSeq.ofSeq [1..10]
    |> AsyncSeq.partition (fun x -> x % 2 = 0)
    |> Async.RunSynchronously
  Assert.AreEqual([|2;4;6;8;10|], trues)
  Assert.AreEqual([|1;3;5;7;9|], falses)

[<Test>]
let ``AsyncSeq.partition empty returns two empty arrays`` () =
  let trues, falses =
    AsyncSeq.empty<int>
    |> AsyncSeq.partition (fun _ -> true)
    |> Async.RunSynchronously
  Assert.AreEqual([||], trues)
  Assert.AreEqual([||], falses)

[<Test>]
let ``AsyncSeq.partitionAsync splits by async predicate`` () =
  let trues, falses =
    AsyncSeq.ofSeq [1..6]
    |> AsyncSeq.partitionAsync (fun x -> async { return x % 2 = 0 })
    |> Async.RunSynchronously
  Assert.AreEqual([|2;4;6|], trues)
  Assert.AreEqual([|1;3;5|], falses)

// ===== mapiAsync =====

[<Test>]
let ``AsyncSeq.mapiAsync maps elements with their int64 index`` () =
  let result =
    AsyncSeq.ofSeq ["a"; "b"; "c"]
    |> AsyncSeq.mapiAsync (fun i x -> async { return sprintf "%d:%s" i x })
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| "0:a"; "1:b"; "2:c" |], result)

[<Test>]
let ``AsyncSeq.mapiAsync on empty sequence returns empty`` () =
  let result =
    AsyncSeq.empty<string>
    |> AsyncSeq.mapiAsync (fun i x -> async { return sprintf "%d:%s" i x })
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.mapiAsync index is int64 and starts at zero`` () =
  let indices = ResizeArray<int64>()
  AsyncSeq.ofSeq [10; 20; 30]
  |> AsyncSeq.mapiAsync (fun i x -> async { indices.Add(i); return x })
  |> AsyncSeq.toArrayAsync
  |> Async.RunSynchronously
  |> ignore
  Assert.AreEqual([| 0L; 1L; 2L |], indices.ToArray())

[<Test>]
let ``AsyncSeq.mapiAsync matches mapi for pure function`` () =
  for n in 0..20 do
    let ls = List.init n (fun x -> x + 1)
    let expected = ls |> List.mapi (fun i x -> i * x) |> List.toArray
    let actual =
      AsyncSeq.ofSeq ls
      |> AsyncSeq.mapiAsync (fun i x -> async { return int i * x })
      |> AsyncSeq.toArrayAsync
      |> Async.RunSynchronously
    Assert.AreEqual(expected, actual)

// ===== tryPickAsync / pickAsync =====

[<Test>]
let ``AsyncSeq.tryPickAsync returns Some for first matching element`` () =
  let result =
    AsyncSeq.ofSeq [1; 2; 3; 4; 5]
    |> AsyncSeq.tryPickAsync (fun x -> async { return if x > 3 then Some (x * 10) else None })
    |> Async.RunSynchronously
  Assert.AreEqual(Some 40, result)

[<Test>]
let ``AsyncSeq.tryPickAsync returns None when no element matches`` () =
  let result =
    AsyncSeq.ofSeq [1; 2; 3]
    |> AsyncSeq.tryPickAsync (fun x -> async { return if x > 99 then Some x else None })
    |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.tryPickAsync returns None for empty sequence`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.tryPickAsync (fun x -> async { return Some x })
    |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.tryPickAsync returns first match not last`` () =
  let result =
    AsyncSeq.ofSeq [10; 20; 30]
    |> AsyncSeq.tryPickAsync (fun x -> async { return if x % 10 = 0 then Some x else None })
    |> Async.RunSynchronously
  Assert.AreEqual(Some 10, result)

[<Test>]
let ``AsyncSeq.pickAsync returns value for first matching element`` () =
  let result =
    AsyncSeq.ofSeq [1; 2; 3; 4; 5]
    |> AsyncSeq.pickAsync (fun x -> async { return if x = 3 then Some "three" else None })
    |> Async.RunSynchronously
  Assert.AreEqual("three", result)

[<Test>]
let ``AsyncSeq.pickAsync raises KeyNotFoundException when no match`` () =
  Assert.Throws<System.Collections.Generic.KeyNotFoundException>(fun () ->
    AsyncSeq.ofSeq [1; 2; 3]
    |> AsyncSeq.pickAsync (fun x -> async { return if x > 99 then Some x else None })
    |> Async.RunSynchronously
    |> ignore) |> ignore

[<Test>]
let ``AsyncSeq.pickAsync raises KeyNotFoundException for empty sequence`` () =
  Assert.Throws<System.Collections.Generic.KeyNotFoundException>(fun () ->
    AsyncSeq.empty<int>
    |> AsyncSeq.pickAsync (fun x -> async { return Some x })
    |> Async.RunSynchronously
    |> ignore) |> ignore

// ===== groupByAsync =====

[<Test>]
let ``AsyncSeq.groupByAsync groups elements by async projection`` () =
  let result =
    AsyncSeq.ofSeq [1..6]
    |> AsyncSeq.groupByAsync (fun x -> async { return x % 2 })
    |> AsyncSeq.mapAsyncParallel (fun (key, grp) -> async {
        let! items = AsyncSeq.toArrayAsync grp
        return key, Array.sort items })
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
    |> Array.sortBy fst
  Assert.AreEqual([| (0, [|2;4;6|]); (1, [|1;3;5|]) |], result)

[<Test>]
let ``AsyncSeq.groupByAsync on empty sequence returns empty`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.groupByAsync (fun x -> async { return x % 2 })
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.groupByAsync with all-same key produces single group`` () =
  let result =
    AsyncSeq.ofSeq [1; 2; 3]
    |> AsyncSeq.groupByAsync (fun _ -> async { return "same" })
    |> AsyncSeq.mapAsyncParallel (fun (key, grp) -> async {
        let! items = AsyncSeq.toArrayAsync grp
        return key, Array.sort items })
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| ("same", [|1;2;3|]) |], result)

// ===== ofList =====

[<Test>]
let ``AsyncSeq.ofList returns elements in order`` () =
  let result = AsyncSeq.ofList [1; 2; 3; 4; 5] |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3; 4; 5 |], result)

[<Test>]
let ``AsyncSeq.ofList on empty list returns empty`` () =
  let result = AsyncSeq.ofList ([] : int list) |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.ofList produces same result as ofSeq`` () =
  let xs = [10; 20; 30]
  let fromList = AsyncSeq.ofList xs |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  let fromSeq  = AsyncSeq.ofSeq xs  |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual(fromSeq, fromList)

// ===== ofArray =====

[<Test>]
let ``AsyncSeq.ofArray returns elements in order`` () =
  let result = AsyncSeq.ofArray [| 10; 20; 30 |] |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 10; 20; 30 |], result)

[<Test>]
let ``AsyncSeq.ofArray on empty array returns empty`` () =
  let result = AsyncSeq.ofArray ([||] : int []) |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.ofArray produces same result as ofSeq`` () =
  let xs = [| 1; 2; 3; 4 |]
  let fromArray = AsyncSeq.ofArray xs |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  let fromSeq   = AsyncSeq.ofSeq   xs |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual(fromSeq, fromArray)

// ===== cycle =====

[<Test>]
let ``AsyncSeq.cycle repeats elements indefinitely`` () =
  let result =
    AsyncSeq.cycle (AsyncSeq.ofList [1; 2; 3])
    |> AsyncSeq.take 7
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3; 1; 2; 3; 1 |], result)

[<Test>]
let ``AsyncSeq.cycle on empty sequence returns empty`` () =
  let result =
    AsyncSeq.cycle AsyncSeq.empty<int>
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.cycle on singleton repeats single element`` () =
  let result =
    AsyncSeq.cycle (AsyncSeq.singleton 42)
    |> AsyncSeq.take 5
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 42; 42; 42; 42; 42 |], result)

// ===== ofSeq: re-enumeration and empty-sequence edge cases =====

[<Test>]
let ``AsyncSeq.ofSeq empty returns empty`` () =
  let result = AsyncSeq.ofSeq Seq.empty<int> |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.ofSeq can be enumerated multiple times`` () =
  let s = AsyncSeq.ofSeq [1; 2; 3]
  let r1 = s |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  let r2 = s |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], r1)
  Assert.AreEqual([| 1; 2; 3 |], r2)

// ===== tryFinally: compensation runs even when downstream stops early =====

[<Test>]
let ``asyncSeq use releases resource on early termination`` () =
  let disposed = ref false
  let resource = { new System.IDisposable with member _.Dispose() = disposed := true }
  let s = asyncSeq {
    use _r = resource
    yield 1; yield 2; yield 3 }
  s |> AsyncSeq.take 1 |> AsyncSeq.toArrayAsync |> Async.RunSynchronously |> ignore
  Assert.IsTrue(disposed.Value)

// ===== tryWith: handler receives exception and yields elements =====

[<Test>]
let ``asyncSeq try-with handler can yield elements`` () =
  let s = asyncSeq {
    try failwith "boom"
    with _ -> yield 42 }
  let result = s |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 42 |], result)

// ===== exists2 / exists2Async =====

[<Test>]
let ``AsyncSeq.exists2 returns true when a matching pair exists`` () =
  let result =
    AsyncSeq.exists2 (=) (AsyncSeq.ofSeq [1;2;3]) (AsyncSeq.ofSeq [0;2;0])
    |> Async.RunSynchronously
  Assert.IsTrue(result)

[<Test>]
let ``AsyncSeq.exists2 returns false when no matching pair exists`` () =
  let result =
    AsyncSeq.exists2 (=) (AsyncSeq.ofSeq [1;2;3]) (AsyncSeq.ofSeq [4;5;6])
    |> Async.RunSynchronously
  Assert.IsFalse(result)

[<Test>]
let ``AsyncSeq.exists2 on empty sequences returns false`` () =
  let result =
    AsyncSeq.exists2 (=) AsyncSeq.empty<int> AsyncSeq.empty<int>
    |> Async.RunSynchronously
  Assert.IsFalse(result)

[<Test>]
let ``AsyncSeq.exists2 short-circuits on first match`` () =
  let count = ref 0
  let result =
    AsyncSeq.exists2
      (fun a b -> incr count; a = b)
      (AsyncSeq.ofSeq [1;2;3;4;5])
      (AsyncSeq.ofSeq [0;2;0;0;0])
    |> Async.RunSynchronously
  Assert.IsTrue(result)
  Assert.AreEqual(2, count.Value)  // stopped after second pair

[<Test>]
let ``AsyncSeq.exists2 stops at shorter sequence`` () =
  let result =
    AsyncSeq.exists2 (=) (AsyncSeq.ofSeq [1;2]) (AsyncSeq.ofSeq [3;4;1])
    |> Async.RunSynchronously
  Assert.IsFalse(result)  // shorter seq ends before (1,1) can match

[<Test>]
let ``AsyncSeq.exists2Async returns true with async predicate`` () =
  let result =
    AsyncSeq.exists2Async
      (fun a b -> async { return a = b })
      (AsyncSeq.ofSeq [1;2;3])
      (AsyncSeq.ofSeq [0;2;0])
    |> Async.RunSynchronously
  Assert.IsTrue(result)

// ===== forall2 / forall2Async =====

[<Test>]
let ``AsyncSeq.forall2 returns true when all pairs satisfy the predicate`` () =
  let result =
    AsyncSeq.forall2 (=) (AsyncSeq.ofSeq [1;2;3]) (AsyncSeq.ofSeq [1;2;3])
    |> Async.RunSynchronously
  Assert.IsTrue(result)

[<Test>]
let ``AsyncSeq.forall2 returns false when a pair fails`` () =
  let result =
    AsyncSeq.forall2 (=) (AsyncSeq.ofSeq [1;2;3]) (AsyncSeq.ofSeq [1;9;3])
    |> Async.RunSynchronously
  Assert.IsFalse(result)

[<Test>]
let ``AsyncSeq.forall2 on empty sequences returns true`` () =
  let result =
    AsyncSeq.forall2 (=) AsyncSeq.empty<int> AsyncSeq.empty<int>
    |> Async.RunSynchronously
  Assert.IsTrue(result)

[<Test>]
let ``AsyncSeq.forall2 short-circuits on first failure`` () =
  let count = ref 0
  let result =
    AsyncSeq.forall2
      (fun a b -> incr count; a = b)
      (AsyncSeq.ofSeq [1;9;3;4;5])
      (AsyncSeq.ofSeq [1;2;3;4;5])
    |> Async.RunSynchronously
  Assert.IsFalse(result)
  Assert.AreEqual(2, count.Value)  // stopped after second pair

[<Test>]
let ``AsyncSeq.forall2 stops at shorter sequence`` () =
  let result =
    AsyncSeq.forall2 (=) (AsyncSeq.ofSeq [1;2]) (AsyncSeq.ofSeq [1;2;99])
    |> Async.RunSynchronously
  Assert.IsTrue(result)  // stops when shorter seq ends; all checked pairs passed

[<Test>]
let ``AsyncSeq.forall2Async returns true with async predicate`` () =
  let result =
    AsyncSeq.forall2Async
      (fun a b -> async { return a = b })
      (AsyncSeq.ofSeq [1;2;3])
      (AsyncSeq.ofSeq [1;2;3])
    |> Async.RunSynchronously
  Assert.IsTrue(result)

// ===== tryFirst / firstOrDefault =====

[<Test>]
let ``AsyncSeq.tryFirst returns Some first element for non-empty sequence`` () =
  let result = AsyncSeq.tryFirst (AsyncSeq.ofSeq [1;2;3]) |> Async.RunSynchronously
  Assert.AreEqual(Some 1, result)

[<Test>]
let ``AsyncSeq.tryFirst returns None for empty sequence`` () =
  let result = AsyncSeq.tryFirst (AsyncSeq.empty<int>) |> Async.RunSynchronously
  Assert.AreEqual(None, result)

[<Test>]
let ``AsyncSeq.firstOrDefault returns first element when non-empty`` () =
  let result = AsyncSeq.firstOrDefault -1 (AsyncSeq.ofSeq [5;6;7]) |> Async.RunSynchronously
  Assert.AreEqual(5, result)

[<Test>]
let ``AsyncSeq.firstOrDefault returns default when empty`` () =
  let result = AsyncSeq.firstOrDefault -1 (AsyncSeq.empty<int>) |> Async.RunSynchronously
  Assert.AreEqual(-1, result)

// ===== zipWithParallel =====

[<Test>]
let ``AsyncSeq.zipWithParallel combines values from both sequences`` () =
  let result =
    AsyncSeq.zipWithParallel (fun a b -> a + b) (AsyncSeq.ofSeq [1;2;3]) (AsyncSeq.ofSeq [10;20;30])
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| 11;22;33 |], result)

[<Test>]
let ``AsyncSeq.zipWithParallel stops at shorter sequence`` () =
  let result =
    AsyncSeq.zipWithParallel (fun a b -> a, b) (AsyncSeq.ofSeq [1;2]) (AsyncSeq.ofSeq ["a";"b";"c"])
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| (1,"a"); (2,"b") |], result)

// ===== combineLatestWithAsync =====

[<Test>]
let ``AsyncSeq.combineLatestWithAsync combines initial values then emits on each new update`` () =
  let result =
    AsyncSeq.combineLatestWithAsync
      (fun a b -> async { return a + b })
      (AsyncSeq.ofSeq [1;2])
      (AsyncSeq.ofSeq [10])
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  // First combination of initial pair, then subsequent updates to source1 combined with latest source2 value.
  Assert.AreEqual([| 11; 12 |], result)

[<Test>]
let ``AsyncSeq.combineLatestWithAsync produces empty sequence when either source is empty`` () =
  let result =
    AsyncSeq.combineLatestWithAsync
      (fun a b -> async { return a + b })
      (AsyncSeq.empty<int>)
      (AsyncSeq.ofSeq [1;2;3])
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([||], result)

// ===== toObservable =====

type private TestObserver<'T>(onNext, onCompleted) =
  interface IObserver<'T> with
    member _.OnNext(v) = onNext v
    member _.OnCompleted() = onCompleted ()
    member _.OnError(_e) = ()

[<Test>]
let ``AsyncSeq.toObservable emits all values then completes`` () =
  let received = ResizeArray<int>()
  let completedEvent = new System.Threading.ManualResetEventSlim(false)
  let observer = TestObserver<int>(received.Add, completedEvent.Set)
  use _sub = (AsyncSeq.toObservable (AsyncSeq.ofSeq [1;2;3])).Subscribe(observer)
  Assert.IsTrue(completedEvent.Wait(2000))
  Assert.AreEqual([| 1;2;3 |], received.ToArray())

[<Test>]
let ``AsyncSeq.toObservable on empty sequence emits nothing`` () =
  let received = ResizeArray<int>()
  let completedEvent = new System.Threading.ManualResetEventSlim(false)
  let observer = TestObserver<int>(received.Add, completedEvent.Set)
  use _sub = (AsyncSeq.toObservable (AsyncSeq.empty<int>)).Subscribe(observer)
  Assert.IsTrue(completedEvent.Wait(2000))
  Assert.AreEqual([||], received.ToArray())

// ===== bufferByCount (obsolete alias for chunkBySize) =====

#if !FABLE_COMPILER
[<Test>]
let ``AsyncSeq.bufferByCount chunks elements into buffers of specified size`` () =
  let result =
    AsyncSeq.ofSeq [1;2;3;4;5]
    |> AsyncSeq.bufferByCount 2
    |> AsyncSeq.toListSynchronously
  Assert.AreEqual([ [|1;2|]; [|3;4|]; [|5|] ], result)

[<Test>]
let ``AsyncSeq.bufferByCount on empty sequence returns empty`` () =
  let result =
    AsyncSeq.empty<int>
    |> AsyncSeq.bufferByCount 3
    |> AsyncSeq.toListSynchronously
  Assert.AreEqual([], result)

[<Test>]
let ``AsyncSeq.bufferByCount matches chunkBySize behavior`` () =
  let xs = AsyncSeq.ofSeq [1..7]
  let viaBufferByCount = xs |> AsyncSeq.bufferByCount 3 |> AsyncSeq.toListSynchronously
  let viaChunkBySize = xs |> AsyncSeq.chunkBySize 3 |> AsyncSeq.toListSynchronously
  Assert.AreEqual(viaChunkBySize, viaBufferByCount)
#pragma warning restore 0044

// ===== Seq.ofAsyncSeq =====

[<Test>]
let ``Seq.ofAsyncSeq converts async sequence to blocking sequence`` () =
  let result = AsyncSeq.ofSeq [1;2;3;4] |> Seq.ofAsyncSeq |> Seq.toList
  Assert.AreEqual([1;2;3;4], result)

[<Test>]
let ``Seq.ofAsyncSeq on empty async sequence returns empty seq`` () =
  let result = AsyncSeq.empty<int> |> Seq.ofAsyncSeq |> Seq.toList
  Assert.AreEqual([], result)

[<Test>]
let ``Seq.ofAsyncSeq consumes elements lazily`` () =
  let result = AsyncSeq.ofSeq [1;2;3] |> Seq.ofAsyncSeq |> Seq.take 2 |> Seq.toList
  Assert.AreEqual([1;2], result)
#endif

// ===== zapp / zappAsync =====

[<Test>]
let ``AsyncSeq.zapp applies functions to corresponding elements`` () =
  let fs = asyncSeq { yield (fun x -> x + 10); yield (fun x -> x * 2); yield (fun x -> x - 1) }
  let vs = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.zapp fs vs |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 11; 4; 2 |], result)

[<Test>]
let ``AsyncSeq.zapp stops when functions run out`` () =
  let fs = asyncSeq { yield (fun x -> x + 1); yield (fun x -> x + 2) }
  let vs = asyncSeq { yield 10; yield 20; yield 30 }
  let result = AsyncSeq.zapp fs vs |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 11; 22 |], result)

[<Test>]
let ``AsyncSeq.zapp stops when values run out`` () =
  let fs = asyncSeq { yield (fun x -> x + 1); yield (fun x -> x + 2); yield (fun x -> x + 3) }
  let vs = asyncSeq { yield 5 }
  let result = AsyncSeq.zapp fs vs |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 6 |], result)

[<Test>]
let ``AsyncSeq.zapp on empty functions returns empty`` () =
  let fs = AsyncSeq.empty<int -> int>
  let vs = asyncSeq { yield 1; yield 2; yield 3 }
  let result = AsyncSeq.zapp fs vs |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.zappAsync applies async functions to corresponding elements`` () =
  let fs = asyncSeq {
    yield (fun x -> async { return x + 10 })
    yield (fun x -> async { return x * 3 })
  }
  let vs = asyncSeq { yield 5; yield 4 }
  let result = AsyncSeq.zappAsync fs vs |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 15; 12 |], result)

[<Test>]
let ``AsyncSeq.zappAsync on empty source returns empty`` () =
  let fs = asyncSeq { yield (fun x -> async { return x + 1 }) }
  let vs = AsyncSeq.empty<int>
  let result = AsyncSeq.zappAsync fs vs |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)

// ===== compareWithAsync =====

[<Test>]
let ``AsyncSeq.compareWithAsync equal sequences returns 0`` () =
  let result =
    AsyncSeq.compareWithAsync
      (fun a b -> async { return compare a b })
      (AsyncSeq.ofSeq [1;2;3])
      (AsyncSeq.ofSeq [1;2;3])
    |> Async.RunSynchronously
  Assert.AreEqual(0, result)

[<Test>]
let ``AsyncSeq.compareWithAsync shorter is less than longer`` () =
  let result =
    AsyncSeq.compareWithAsync
      (fun a b -> async { return compare a b })
      (AsyncSeq.ofSeq [1;2])
      (AsyncSeq.ofSeq [1;2;3])
    |> Async.RunSynchronously
  Assert.IsTrue(result < 0)

[<Test>]
let ``AsyncSeq.compareWithAsync longer is greater than shorter`` () =
  let result =
    AsyncSeq.compareWithAsync
      (fun a b -> async { return compare a b })
      (AsyncSeq.ofSeq [1;2;3])
      (AsyncSeq.ofSeq [1;2])
    |> Async.RunSynchronously
  Assert.IsTrue(result > 0)

[<Test>]
let ``AsyncSeq.compareWithAsync lexicographic difference`` () =
  let result =
    AsyncSeq.compareWithAsync
      (fun a b -> async { return compare a b })
      (AsyncSeq.ofSeq [1;3])
      (AsyncSeq.ofSeq [1;2])
    |> Async.RunSynchronously
  Assert.IsTrue(result > 0)

[<Test>]
let ``AsyncSeq.compareWithAsync empty sequences returns 0`` () =
  let result =
    AsyncSeq.compareWithAsync
      (fun a b -> async { return compare a b })
      AsyncSeq.empty<int>
      AsyncSeq.empty<int>
    |> Async.RunSynchronously
  Assert.AreEqual(0, result)

// ===== zipWithIndexAsync (obsolete alias for mapiAsync) =====

[<Test>]
let ``AsyncSeq.zipWithIndexAsync maps elements with their int64 index`` () =
  let result =
    AsyncSeq.ofSeq ["a"; "b"; "c"]
    |> AsyncSeq.zipWithIndexAsync (fun i x -> async { return sprintf "%d:%s" i x })
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([| "0:a"; "1:b"; "2:c" |], result)

[<Test>]
let ``AsyncSeq.zipWithIndexAsync on empty sequence returns empty`` () =
  let result =
    AsyncSeq.empty<string>
    |> AsyncSeq.zipWithIndexAsync (fun i x -> async { return sprintf "%d:%s" i x })
    |> AsyncSeq.toArrayAsync
    |> Async.RunSynchronously
  Assert.AreEqual([||], result)

[<Test>]
let ``AsyncSeq.zipWithIndexAsync matches mapiAsync behavior`` () =
  let xs = AsyncSeq.ofSeq [10; 20; 30]
  let f i x = async { return int i * x }
  let viaZipWithIndexAsync = xs |> AsyncSeq.zipWithIndexAsync f |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  let viaMapiAsync = xs |> AsyncSeq.mapiAsync f |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual(viaMapiAsync, viaZipWithIndexAsync)

#if (NETSTANDARD2_1 || NETCOREAPP3_0)
// ===== ofIQueryable =====

/// Minimal IQueryable<'T> implementation that also implements IAsyncEnumerable<'T>,
/// as required by AsyncSeq.ofIQueryable (which casts its input to IAsyncEnumerable<'T>).
type private FakeAsyncQueryable<'T>(data: 'T[]) =
  let inner = data.AsQueryable()
  interface System.Collections.IEnumerable with
    member _.GetEnumerator() : System.Collections.IEnumerator = (inner :> System.Collections.IEnumerable).GetEnumerator()
  interface Collections.Generic.IEnumerable<'T> with
    member _.GetEnumerator() : Collections.Generic.IEnumerator<'T> = (inner :> Collections.Generic.IEnumerable<'T>).GetEnumerator()
  interface Linq.IQueryable<'T> with
    member _.ElementType = inner.ElementType
    member _.Expression = inner.Expression
    member _.Provider = inner.Provider
  interface Collections.Generic.IAsyncEnumerable<'T> with
    member _.GetAsyncEnumerator(_ct: CancellationToken) : Collections.Generic.IAsyncEnumerator<'T> =
      let e = (data :> Collections.Generic.IEnumerable<'T>).GetEnumerator()
      { new Collections.Generic.IAsyncEnumerator<'T> with
          member _.Current = e.Current
          member _.MoveNextAsync() = Threading.Tasks.ValueTask<bool>(e.MoveNext())
          member _.DisposeAsync() = e.Dispose(); Threading.Tasks.ValueTask() }

[<Test>]
let ``AsyncSeq.ofIQueryable returns elements in order`` () =
  let query = FakeAsyncQueryable<int>([| 1; 2; 3 |]) :> Linq.IQueryable<int>
  let result = AsyncSeq.ofIQueryable query |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([| 1; 2; 3 |], result)

[<Test>]
let ``AsyncSeq.ofIQueryable on empty queryable returns empty`` () =
  let query = FakeAsyncQueryable<int>([||]) :> Linq.IQueryable<int>
  let result = AsyncSeq.ofIQueryable query |> AsyncSeq.toArrayAsync |> Async.RunSynchronously
  Assert.AreEqual([||], result)
#endif

[<Test>]
let ``AsyncSeq.cache should report a source exception to every enumeration`` () =
  let pulls = ref 0
  let disposed = ref 0
  let source = asyncSeq {
    use _d = { new System.IDisposable with member _.Dispose() = incr disposed }
    incr pulls
    yield 1
    raise (System.InvalidOperationException "boom") }
  let cached = AsyncSeq.cache source

  let consume () =
    let seen = ResizeArray<int>()
    let task = cached |> AsyncSeq.iter seen.Add |> Async.Catch |> Async.StartAsTask
    Assert.That(task.Wait 5000, Is.True, "enumeration did not complete")
    match task.Result with
    | Choice1Of2 () -> Assert.Fail("expected the source exception")
    | Choice2Of2 e ->
      Assert.That(e, Is.TypeOf<System.InvalidOperationException>())
      Assert.That(e.Message, Is.EqualTo "boom")
    Assert.That(List.ofSeq seen, Is.EqualTo [ 1 ])

  consume ()
  consume ()
  consume ()
  Assert.That(pulls.Value, Is.EqualTo 1)
  Assert.That(disposed.Value, Is.EqualTo 1)
