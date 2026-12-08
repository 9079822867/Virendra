-- Client items #18 (vendor circle code) and #19 (range-wise margin).
-- Generated from Backup_SP_RechargeRequestValidation_20261208.sql / Backup_usp_RechargeCreate_20261208.sql.
-- To undo: run the two Backup_*.sql files with CREATE changed to ALTER.
ALTER PROC [dbo].[SP_RechargeRequestValidation]
(  @UserId int=0
  ,@MobileNo varchar(50)=null
  ,@Amount decimal(10,2)=0
  ,@OpId int=0
  ,@CircleId int=0
  ,@RefTxnId varchar(50)=null
  ,@IPAddress varchar(50)=null
  ,@ErrorCode int=1 output
  ,@ErrorDesc varchar(50)=null output
  ,@Log nvarchar(250)=null output
  ,@SerialCircleCode varchar(10)=null output
  ,@SerialCircleId int=0 output
  ,@SwitchTypeId int=2 output
  ,@DebitAmount decimal(10,2) =0 output
  ,@Api1 int=0 output
  ,@Api2 int=0 output
  ,@Api3 int=0 output
  ,@OpTypeId int =0 output
  ,@CommAmount decimal(10,2) =0 output
)
AS
BEGIN
set @Log =', sp-begin'

DECLARE @IsActive bit=0, 
		@LoginIP varchar(50)=null,
		@PackageId int=0,@BlockAmount decimal(18,4)=0.00,
	@apiname varchar(100), @failed bit=0, @Offline bit=0, @pross bit=0,@WalletType int

--select @apiname=ApiName from View_ApiListWithBalance where Id=(select coalesce(API1_Id,API2_Id,API3_Id,0) from Operator where Id=@OpId)

select @apiname=ApiName from ApiSource where Id=(select coalesce(API1_Id,API2_Id,API3_Id,0) from Operator where Id=@OpId)
select @SwitchTypeId= SwitchTypeId, @api1=API1_Id, @api2=API2_Id, @api3=API3_Id,@OpTypeId=OpTypeId from Operator where Id=@OpId
set @WalletType=1--isnull((select WalletTypeId from operatortype where Id=@OpTypeId),1)
			
set @DebitAmount =@Amount

if(@SwitchTypeId=2 and @apiname like '%Failed%' and @apiname like '%default%')
	set @failed=1
else if(@SwitchTypeId=2 and  @apiname like '%Offline%' and @apiname like '%default%')
	set @Offline=1
else if(@SwitchTypeId=2 and @apiname like '%Processing%' and @apiname like '%default%')
    set @pross=1


if(not exists(select Id from [User] where Id=@UserId))
begin
  set @ErrorCode =1
  set @ErrorDesc ='Authentication Failed!'
  set @Log+=', auth_fail'
end
else if(len(@RefTxnId)>30)
	begin
	  set @ErrorCode =22
      set @ErrorDesc = 'Invalid Request-Id(max 30 digits allowed)'
	   set @Log+=', Invalid Request-Id(max 30 digits allowed)'
	end	
else 
begin
	select  @IsActive=IsActive,@LoginIP=LoginIP,@PackageId=PackageId  from [User] where Id=@UserId
	

	if(@IsActive=0)
	begin
	  set @ErrorCode =17
      set @ErrorDesc ='User Not Active!'
	  set @Log+=', UserNotActive'
	end
	--else if(not (@LoginIP like '%'+@IpAddress+'%' or  @LoginIP like '%*%'))
	--begin
	--  set @ErrorCode =18
 --     set @ErrorDesc ='Invalid Request From IP '+@IpAddress
	--end
    else if(exists(select Id from Recharge where UserId = @UserId and CustomerNo= @MobileNo and Amount=@amount and StatusId in(1,3) and datediff(minute, requesttime, getdate())<=5))
	begin
	set @ErrorCode =21
    set @ErrorDesc = 'Frequent Request.'
	set @Log+=', Frequent Request'
	end
	else if( @Offline=1)
	begin
	 set @ErrorCode =100
     set @ErrorDesc = 'Operator Service Down.'
	  set @Log+=', DefaultOffline'
	end
	else if(not @Offline=1 and exists(select Id from Recharge where UserId = @UserId and UserTxnId= @RefTxnId))
	begin
	  set @ErrorCode =16
      set @ErrorDesc = 'Duplicate Request!'
	   set @Log+=', DuplicateRequest'
	end		
	else 
	begin

	Declare @IsCirclePack bit=0, @DailyLimit decimal(18,2)=0, @UsedLimit decimal(18,2)=0,  @IsValidLimit bit=1
	if(not @Offline=1)
	begin
		Declare @Comm decimal(10,2)=0, @AmtTypeId int=5, @CommTypeId int=2, @UserBalc decimal(18,2)=0

		if(exists(select Id from PackageComm where OpId=@OpId and PackId=@PackageId))
		begin
			select @Comm =isnull(CommAmt,0), 
			@AmtTypeId=AmtTypeId, 
			@CommTypeId=CommTypeId, 
			@IsCirclePack=coalesce(IsCirclePack,0),
			@DailyLimit=coalesce(DailyLimit,0),  
			@UsedLimit=coalesce(UsedLimit,0)  
			from PackageComm 
			where OpId=@OpId and PackId=@PackageId	
				    
			select @DebitAmount = dbo.Fn_GetDebitAmount(@OpId,@Amount,@Comm,@AmtTypeId,@CommTypeId)

			if(@IsCirclePack=0 and @DailyLimit>0)
			begin
			if(not ((@DailyLimit-@UsedLimit)> @DebitAmount))
			begin
			set @IsValidLimit=0
			end
			end
		end

		-- Range-wise margin (PackageCommRange, client item #19): a matching amount range overrides
		-- the operator margin. Operator-specific rows win over 'All', then the narrowest range.
		if exists(select 1 from PackageCommRange r where r.PackId=@PackageId and @Amount between r.MinVal and r.MaxVal
				  and (isnull(r.OpFilter,'') in ('','All') or cast(@OpId as varchar(20)) in (select ltrim(rtrim(ivalue)) from dbo.DelimitedSplit8K(r.OpFilter,',') where ivalue is not null))
				  and (isnull(r.CircleFilter,'') in ('','All') or cast(case when @CircleId > 0 then @CircleId else @SerialCircleId end as varchar(20)) in (select ltrim(rtrim(ivalue)) from dbo.DelimitedSplit8K(r.CircleFilter,',') where ivalue is not null)))
		begin
			select top 1 @Comm=isnull(r.CommAmt,0), @AmtTypeId=isnull(r.AmtTypeId,5), @CommTypeId=isnull(r.CommTypeId,2)
			from PackageCommRange r
			where r.PackId=@PackageId and @Amount between r.MinVal and r.MaxVal
				  and (isnull(r.OpFilter,'') in ('','All') or cast(@OpId as varchar(20)) in (select ltrim(rtrim(ivalue)) from dbo.DelimitedSplit8K(r.OpFilter,',') where ivalue is not null))
				  and (isnull(r.CircleFilter,'') in ('','All') or cast(case when @CircleId > 0 then @CircleId else @SerialCircleId end as varchar(20)) in (select ltrim(rtrim(ivalue)) from dbo.DelimitedSplit8K(r.CircleFilter,',') where ivalue is not null))
			order by case when isnull(r.OpFilter,'') in ('','All') then 1 else 0 end, (r.MaxVal - r.MinVal), r.Id
			select @DebitAmount = dbo.Fn_GetDebitAmount(@OpId,@Amount,@Comm,@AmtTypeId,@CommTypeId)
		end
			--if(@WalletType=2)
			--select top(1) @UserBalc = Cl_Bal from BillTxnLedger where UserId=@UserId order by Id desc
			--else
			select top(1) @UserBalc = Cl_Bal from TxnLedger where UserId=@UserId order by Id desc

     end 
	set @BlockAmount=isnull((select top(1) UserBalLock from userprofile where Userid=@UserID),0)
	if(not @Offline=1 and @UserBalc-@BlockAmount<@DebitAmount)
		begin
		set @ErrorCode =9
        set @ErrorDesc ='Insufficient Balance'
		set @Log+=', userLowBalc'
		end
		else if(@IsValidLimit=0)	
		begin
		set @ErrorCode =28
		set @ErrorDesc = 'Error-28, Contact to Administrator'
		set @Log+=', Operator Limit Exceeded'
		end
		else
		begin
		set @Log+=', getswitch_api_optype'
		    if(@Offline=1)
		      set @ErrorCode=100
			else if(@Failed=1)
			  set @ErrorCode=101
			else
			  set @ErrorCode=0
			--declare @opName varchar(50), @OpCode varchar(10), @IsSwitch bit
			
			
			--if(@CircleId>0)
			--begin
			--select @SerialCircleId=Id, @SerialCircleCode=CircleCode from Circle where Id=@CircleId

			--end
			--else if(exists(select CircleId from OperatorSerial where Series=LEFT(@MobileNo,4)))
			--begin
			--set @Log+=', getcircle'
			--select @SerialCircleId=CircleId ,@CircleId=CircleId from OperatorSerial where Series=LEFT(@MobileNo,4)
			--select @SerialCircleCode=CircleCode from Circle where Id=@SerialCircleId
			--end


			
				declare @blockroute int=0, @blockroutetype int =0, @blockroutestatus int=0

				select top(1) @blockroute=Id, @blockroutetype=SettingTypeId, @blockroutestatus=SendStatusId from BlockRoute
						where  ((Amounts is not null and @Amount in (select cast(ivalue as int) from dbo.DelimitedSplit8K(Amounts,',') where ivalue is not null)) or
							  (AmountRanges is not null and exists(select * from dbo.DelimitedSplit8K(AmountRanges,',') x where x.ivalue is not null and @Amount between cast(SUBSTRING(x.ivalue, 0, charindex('-',x.ivalue)) as bigint) and  cast(SUBSTRING(x.ivalue, charindex('-',x.ivalue)+1,len(x.ivalue) ) as bigint)) )) AND
							  (UserFilter is null or UserFilter='All' or @UserId in (select ivalue from dbo.DelimitedSplit8K(UserFilter,',') where ivalue is not null)) AND
							  (CircleFilter is null or CircleFilter='All' or @CircleId in (select ivalue from dbo.DelimitedSplit8K(CircleFilter,',') where ivalue is not null)) AND
							  (OpFilter is null or  OpFilter='All' or  @OpId in (select ivalue from dbo.DelimitedSplit8K(OpFilter,',') where ivalue is not null))
						order by SettingTypeId

				if((@blockroutetype=1 or @blockroutetype=0)and @blockroute>0)
				begin
				set @ErrorCode =103
				set @ErrorDesc ='Service Down.'
				set @Log= concat(@Log,', RouteBlocked')
				end
				else if(@blockroutetype=2 and @blockroute>0)
				begin
				set @ErrorCode =104
				set @ErrorDesc =isnull(nullif(@blockroutestatus,0),2)
				set @Log= concat(@Log,', Recharge Callback Thread')
				end

			set @Log+=',-done'
		end
	
	end
	
end
	set @Log+=', sp-end'
END
GO

ALTER PROC [dbo].[usp_RechargeCreate] ( 
  --INPUT PARAMETERS 
  @ApiId         INT =NULL, 
  @UserId        INT=0, 
  @IPAddress     VARCHAR(50)=NULL, 
  @CustomerNo    VARCHAR(50)=NULL, 
  @Amount        DECIMAL(10, 2)=0, 
  @OpId          INT=0, 
  @CircleId      INT=0, 
  @UserTxnId     VARCHAR(50)=NULL, 
  @OurRef        VARCHAR(50)=NULL, 
  @DebitAmount   DECIMAL(10, 4), 
  @IsSwitch      BIT=0, 
  @SwitchedRecId BIGINT=0, 
  @MediumId      INT=0, 
  @SwitchTypeId  INT=0, 
  @CircleFilter  VARCHAR(500)=NULL, 
 --, @UserFilter  VARCHAR(500)=NULL 
  --OUTPUT PARAMETERS 
  @ApiUrl        VARCHAR(500) =NULL output, 
  @Method        VARCHAR(50)=NULL output, 
  @ContentType   VARCHAR(100)=NULL output, 
  @ResType       VARCHAR(100)=NULL output, 
  @PostData      VARCHAR(500)=NULL output, 
  @UrlId         INT =0 output, 
  @ApiUserId     VARCHAR(50)=NULL output, 
  @ApiPassword   VARCHAR(100)=NULL output, 
  @ApiOptional   VARCHAR(100)=NULL output, 
  @OpCode        VARCHAR(50)=NULL output, 
  @ExtraUrl varchar(500)=null output,	
  @ExtraUrlData varchar(500)=null output,
  @RecId         BIGINT=0 output, 
  @TxnId         BIGINT=0 output, 
  @ErrorCode     INT=1 output, 
  @ErrorDesc     VARCHAR(50)=NULL output, 
  @Log           NVARCHAR(250)='none' output, 
  @ApiTypeId     INT =0 output, 
  @ApiBal        DECIMAL(18, 2) =0 output, 
  @LapuBal       DECIMAL(18, 2) =0 output,
  @Comm1		     DECIMAL(18, 2) =0 output,
  @CircleCode    VARCHAR(100)=NULL output ,
  @CircleExtraUrl    VARCHAR(100)=NULL output ,
  @CircleExtraData    VARCHAR(100)=NULL output )
AS 
  BEGIN 
      DECLARE @splog VARCHAR(250) 
	  declare @RequestGap int=0,@RequestGapCount int=0,@IsRequestGap int=0,@blockroute int=0, @qsize int=0,@OpTypeId int,@Wallettypeid int=1;
    Declare @apiPackId int =0, @apiComm decimal(10,4)=0, @apiAmtTypeId int=5, @apiCommTypeId int=2,@apiDebitAmount decimal(10,4)=0, @usercommamt decimal(10,4)=0, @apicommamt decimal(10,4)=0;
	set @OpTypeId=isnull((select OpTypeId from operator where id=@OpId),0)
	set @Wallettypeid=isnull((select WalletTypeId from OperatorType where id=@OpTypeId),1)
	select @apiDebitAmount=@Amount, @usercommamt=@Amount-@DebitAmount
	select  @apicommamt=@Amount-@apiDebitAmount

	  SET @splog ='sp-begin' 

      DECLARE @url     VARCHAR(250), 
              @userbal DECIMAL(18, 2), 
              @apiname VARCHAR(100), 
              @failed  BIT=0, 
              @success  BIT=0, 
              @Offline BIT=0, 
              @pross   BIT=0 ,
			  @IsRecCreate   BIT=0 ,
			  @IsApiActive   BIT=0 

      --select @ApiBal=cl_bal,@apiname=ApiName from View_ApiListWithBalance where Id=@ApiId 
      --select @userbal=cl_bal from View_UserListWithBalance where Id= @UserId 

      SELECT @ApiBal = apibal, 
             @apiname = apiname, 
             @ApiTypeId = apitypeid, 
             @ApiUserId = apiuserid, 
             @ApiPassword = apipassword, 
             @ApiOptional = remark ,
			 @IsApiActive=ISNULL(IsActive,0),
			 @RequestGap=RequestGap,
			 @apiPackId=ApiPackid,
			 @qsize=isnull(TxnQSize,0)
      FROM   apisource  with(nolock)
      WHERE  id = @ApiId 

      --SELECT @userbal = userbal FROM   [user]  WHERE  id = @UserId 
	  --if(@Wallettypeid=2)
	  --select top(1) @userbal = Cl_Bal from BillTxnLedger with(nolock) where UserId=@UserId order by Id desc
	  --else
	  select top(1) @userbal = Cl_Bal from TxnLedger with(nolock) where UserId=@UserId order by Id desc

      SELECT @UrlId = id, 
             @ApiUrl = url, 
             @Method = method, 
             @ContentType = contenttype, 
             @ResType = restype, 
             @PostData = postdata 
      FROM   apiurl  with(nolock)
      WHERE  apiid = @ApiId 
          AND urltypeid = 1 

      SELECT @OpCode = opcode , @ExtraUrl=ExtraUrl, @ExtraUrlData=ExtraUrlData, @qsize=MaxQSize FROM   operatorcode  with(nolock)  WHERE  apiid = @ApiId    AND opid = @OpId 
	  SELECT @CircleCode = [CircleCode],@CircleExtraUrl=ExtraUrl,@CircleExtraData=ExtraUrlData  FROM   CircleCode  with(nolock)  WHERE  apiid = @ApiId    AND circleid = @CircleId 
      IF( @apiname LIKE '%Failed%'  AND @apiname LIKE '%default%' ) 
        SET @failed=2 
      ELSE IF( @apiname LIKE '%Offline%' AND @apiname LIKE '%default%' ) 
        SET @Offline=2 
      ELSE IF( @apiname LIKE '%Processing%'   AND @apiname LIKE '%default%' ) 
        SET @pross=3 
	 ELSE IF( @apiname LIKE '%Success%'   AND @apiname LIKE '%default%' ) 
        SET @success=1 
			--declare @RequestGap int=0,@RequestGapCount int=0,@IsRequestGap int=0;
	If(@RequestGap>0 and 1=1)
		begin
			--select @RequestGapCount=count(r.Id)
			--from RechargeGap g  with(nolock)
			--join Recharge r  with(nolock) ON  r.Id=g.RecId
			--join ApiSource a  with(nolock) ON r.ApiId=a.Id
			--where g.IsSent=0  and   r.StatusId=2 and  a.RequestGap>0 and DATEADD(SECOND,a.RequestGap,g.AddedDate) < GETDATE() and  r.ResendTime is null

			--if(@RequestGapCount>0)
			--begin
				set @IsRequestGap=1
				set @pross=1

			--end

		end

		declare @IsCirclePack bit=0, @DailyLimit decimal(18,2)=0, @UsedLimit decimal(18,2)=0,  @IsValidLimit bit=1

		if(not @Offline=1)
			begin

				Declare @PackId int =0, @Comm decimal(10,4)=0, @AmtTypeId int=5, @CommTypeId int=2, @UserBalc decimal(18,2)=0

				select @PackId=isnull(PackageId ,0)from [User] where Id=@UserId

				if(exists(select Id from PackageComm where OpId=@OpId and PackId=@PackId))
				begin
					select @Comm =isnull(CommAmt,0), @AmtTypeId=AmtTypeId, @CommTypeId=CommTypeId,@IsCirclePack=IsCirclePack  from PackageComm where OpId=@OpId and PackId=@PackId
					set @Comm1=@Comm
					if(@IsCirclePack=1)
					begin

					select @Comm =isnull(CommAmt,0), @AmtTypeId=AmtTypeId, @CommTypeId=CommTypeId ,@DailyLimit=coalesce(DailyLimit,0), @UsedLimit=coalesce(UsedLimit,0)  
					from PackageCommCircle 
					where OpId=@OpId and CircleId=@CircleId and PackId=@PackId
					set @Comm1=@Comm

					select @DebitAmount = dbo.Fn_GetDebitAmount(@OpId,@Amount,@Comm,@AmtTypeId,@CommTypeId)
					select @apiDebitAmount=@Amount, @usercommamt=@Amount-@DebitAmount

					if(@CircleId>0 and @DailyLimit>0)
					begin
					if(not ((@DailyLimit-@UsedLimit)> @DebitAmount))
					begin
					set @IsValidLimit=0
					end
					end


					end
				

				end

				-- Range-wise margin (PackageCommRange, client item #19): a matching amount range overrides
		-- the operator margin. Operator-specific rows win over 'All', then the narrowest range.
		if exists(select 1 from PackageCommRange r where r.PackId=@PackId and @Amount between r.MinVal and r.MaxVal
				  and (isnull(r.OpFilter,'') in ('','All') or cast(@OpId as varchar(20)) in (select ltrim(rtrim(ivalue)) from dbo.DelimitedSplit8K(r.OpFilter,',') where ivalue is not null))
				  and (isnull(r.CircleFilter,'') in ('','All') or cast(@CircleId as varchar(20)) in (select ltrim(rtrim(ivalue)) from dbo.DelimitedSplit8K(r.CircleFilter,',') where ivalue is not null)))
		begin
			select top 1 @Comm=isnull(r.CommAmt,0), @AmtTypeId=isnull(r.AmtTypeId,5), @CommTypeId=isnull(r.CommTypeId,2)
			from PackageCommRange r
			where r.PackId=@PackId and @Amount between r.MinVal and r.MaxVal
				  and (isnull(r.OpFilter,'') in ('','All') or cast(@OpId as varchar(20)) in (select ltrim(rtrim(ivalue)) from dbo.DelimitedSplit8K(r.OpFilter,',') where ivalue is not null))
				  and (isnull(r.CircleFilter,'') in ('','All') or cast(@CircleId as varchar(20)) in (select ltrim(rtrim(ivalue)) from dbo.DelimitedSplit8K(r.CircleFilter,',') where ivalue is not null))
			order by case when isnull(r.OpFilter,'') in ('','All') then 1 else 0 end, (r.MaxVal - r.MinVal), r.Id
			select @DebitAmount = dbo.Fn_GetDebitAmount(@OpId,@Amount,@Comm,@AmtTypeId,@CommTypeId)
			set @Comm1=@Comm
			select @apiDebitAmount=@Amount, @usercommamt=@Amount-@DebitAmount
		end

				if(exists(select Id from PackageComm where OpId=@OpId and PackId=@apiPackId))
				begin
					select @apiComm =isnull(CommAmt,0), @apiAmtTypeId=AmtTypeId, @apiCommTypeId=CommTypeId from PackageComm where OpId=@OpId and PackId=@apiPackId
					select @apiDebitAmount = dbo.Fn_GetDebitAmount(@OpId,@Amount,@apiComm,@apiAmtTypeId,@apiCommTypeId)
					select  @apicommamt=@Amount-@apiDebitAmount

				end

			 end 

		select  @blockroute=count(1) from BlockRoute
		where SettingTypeId=1 and (Amounts is null or @Amount in (select cast(ivalue as int) from dbo.DelimitedSplit8K(Amounts,',') where ivalue is not null)) AND
			  (AmountRanges is null or exists(select * from dbo.DelimitedSplit8K(AmountRanges,',') x where x.ivalue is not null and @Amount between cast(SUBSTRING(x.ivalue, 0, charindex('-',x.ivalue)) as bigint) and  cast(SUBSTRING(x.ivalue, charindex('-',x.ivalue)+1,len(x.ivalue) ) as bigint)) ) AND
			  (UserFilter is null or UserFilter='All' or @UserId in (select ivalue from dbo.DelimitedSplit8K(UserFilter,',') where ivalue is not null)) AND
			  (CircleFilter is null or CircleFilter='All' or @CircleId in (select ivalue from dbo.DelimitedSplit8K(CircleFilter,',') where ivalue is not null)) AND
			  (OpFilter is null or  OpFilter='All' or  @OpId in (select ivalue from dbo.DelimitedSplit8K(OpFilter,',') where ivalue is not null))
		if(isnull(@qsize,0)>0 and (select count(Id) from Recharge with(nolock) where StatusId in(3,5) and OpId=@OpId and ApiId=@ApiId)> isnull(@qsize,0))-- 3 pending --5 hold
		begin
		    SET @ErrorCode =33 
            SET @ErrorDesc ='Error, Contact Administrator.' 
            SET @splog= Concat(@splog, ', q-size-full') 
			set @IsRecCreate=1
		end 
		else 
		
		if(@blockroute=1)
		begin
		 set @ErrorCode =103
		  set @ErrorDesc ='Service Down.'
		  set @splog= concat(@splog,', RouteBlocked')
		end
	 ELSE  
	 
	 IF(not @IsApiActive=1)
	   BEGIN 
            SET @ErrorCode =10 
            SET @ErrorDesc = 'Api Not Active' 
            SET @splog= Concat(@splog, ', Api Not Active') 
			SET @IsRecCreate=1
        END 
      ELSE IF( @Offline = 2 ) 
        BEGIN 
            SET @ErrorCode =100 
            SET @ErrorDesc = 'Operator Service Down.' 
            SET @splog= Concat(@splog, ', serverOffline') 
        END 
      ELSE IF(( @userbal IS NULL OR @DebitAmount > @userbal   OR @userbal < 0) and @SwitchedRecId<=0) 
        BEGIN 
            SET @ErrorCode =9 
            SET @ErrorDesc ='Insufficient Balance' 
            SET @splog= Concat(@splog, ', userlowBalc') 
        END 
      ELSE IF( NOT @failed = 2 AND NOT @pross = 3  AND ( @ApiBal IS NULL OR @DebitAmount > @ApiBal OR @ApiBal < 0 )  AND NOT @ApiTypeId = 1 ) --not @ApiTypeId =1 
        BEGIN 
            SET @ErrorCode =10 
            SET @ErrorDesc ='Error, Contact Administrator.' 
            SET @splog= Concat(@splog, ', lowApiBal') 
			set @IsRecCreate=1
        END 
      ELSE IF( NOT @failed = 2 AND NOT @pross = 3  AND @OpCode IS NULL ) 
        BEGIN 
            SET @ErrorCode =11 
            SET @ErrorDesc ='Error, Contact Administrator.' 
            SET @splog= Concat(@splog, ', opcodeNotSet') 
			set @IsRecCreate=1
        END 
      ELSE IF( NOT @failed = 2  AND NOT @pross = 3 AND @ApiUrl IS NULL ) 
        BEGIN 
            SET @ErrorCode =14 
            SET @ErrorDesc ='Error, Contact Administrator.' 
            SET @splog= Concat(@splog, ', UrlNotSet') 
			set @IsRecCreate=1
        END 
     ELSE IF(not @SwitchedRecId>0 and exists(select Id from Recharge with(nolock) where UserId = @UserId and not StatusId=2 and CustomerNo= @CustomerNo and Amount=@amount and datediff(minute, requesttime, getdate())<=5))
		BEGIN
		SET @ErrorCode =102
		SET @ErrorDesc = 'Already Processing Frequent Request.(e-21)'
		SET @Log+=', Frequent Request(e-21)'
		END
	  ELSE IF(@IsValidLimit=0) 
        BEGIN 
        set @ErrorCode =28
		set @ErrorDesc = 'Error-28, Contact to Administrator'
		set @Log+=', Circle Limit Exceeded'
		--set @IsRecCreate=1
        END 	  
	   ELSE IF(@apicommamt>0 and @usercommamt>@apicommamt) 
        BEGIN 
        set @ErrorCode =32
		set @ErrorDesc = 'Error-32, Contact to Administrator'
		set @Log+=', Invalid Commision Amt( user-comm>api-comm) '
		set @IsRecCreate=1
        END 
	  ELSE 
        BEGIN 
            IF( @SwitchedRecId > 0 ) 
              BEGIN 
                  SET @splog= Concat(@splog, ', switched') 
				 -- if(@Wallettypeid=2)
					--begin
				 -- if not exists(select 1 from BillTxnLedger  with(nolock) where RecId=@SwitchedRecId and TxnTypeId=1 and AmtTypeId=2)
				 -- begin

				 --  DECLARE @tbl_identity22 TABLE  (   maxval BIGINT   ) 

				 --   SET @splog= Concat(@splog, ', InsertBillTXN') 

     --             INSERT INTO BillTxnLedger 
     --                         (recid, 
     --                          userid, 
     --                          reftxnid, 
     --                          txndate, 
     --                          op_bal, 
     --                          cr_amt, 
     --                          db_amt, 
     --                          txntypeid, 
     --                          amttypeid, 
     --                          remark, 
     --                          addedbyid 
     --             --,LapuId 
     --             ) 
     --             output      inserted.id 
     --             INTO @tbl_identity22 
     --             VALUES     ( @SwitchedRecId, 
     --                          @UserId, 
     --                          @OurRef, 
     --                          Getdate(), 
     --                          Isnull((SELECT top(1) cl_bal  FROM   BillTxnLedger with(nolock) WHERE userid = @UserId ORDER BY Id desc), 0  ), 
     --                          0, 
     --                          @DebitAmount, 
     --                          1 --Recharge 
     --                          , 
     --                          2 --debit 
     --                          , 
     --                          'BillPayment', 
     --                          @UserId 
     --             --,(case when @LapuId>0 then @LapuId else NULL end) 
     --             ) 

				 --  SELECT @TxnId = maxval 
     --           FROM   @tbl_identity22 

     --             DELETE FROM @tbl_identity22 

     --             SET @splog= Concat(@splog, ', -done') 

				 -- end
				 --   UPDATE recharge 
     --             SET    apiid = @ApiId, 
     --                    ourreftxnid = @OurRef ,
					--	 LapuId=(case when @LapuId>0 then @LapuId else LapuId end),
					--	 LapuNo=(case when @LapuId>0 then @LapuNo else LapuNo end) ,
					--	 BTxnID=(case when @TxnId>0 then @TxnId else BTxnID end), 
					--	 Recharge_Commision=@usercommamt,
					--	 ApiComm=@apicommamt  
     --             WHERE  Id = @SwitchedRecId 

     --             SELECT @TxnId = BTxnID,  @RecId = @SwitchedRecId  FROM   recharge   with(nolock) WHERE  id = @SwitchedRecId 

					--end
					--else
					--	begin
						if not exists(select 1 from TxnLedger  with(nolock) where RecId=@SwitchedRecId and TxnTypeId=1 and AmtTypeId=2)
				  begin

				   DECLARE @tbl_identity2 TABLE  (   maxval BIGINT   ) 

				    SET @splog= Concat(@splog, ', InsertTXN') 

                  INSERT INTO TxnLedger 
                              (recid, 
                               userid, 
                               reftxnid, 
                               txndate, 
                               op_bal, 
                               cr_amt, 
                               db_amt, 
                               txntypeid, 
                               amttypeid, 
                               remark, 
                               addedbyid 
                  --,LapuId 
                  ) 
                  output      inserted.id 
                  INTO @tbl_identity2 
                  VALUES     ( @SwitchedRecId, 
                               @UserId, 
                               @OurRef, 
                               Getdate(), 
                               Isnull((SELECT top(1) cl_bal  FROM   txnledger with(nolock) WHERE userid = @UserId ORDER BY Id desc), 0  ), 
                               0, 
                               @DebitAmount, 
                               1 --recharge 
                               , 
                               2 --debit 
                               , 
                               'recharge', 
                               @UserId 
                  --,(case when @LapuId>0 then @LapuId else NULL end) 
                  ) 

				   SELECT @TxnId = maxval 
                  FROM   @tbl_identity2 

                  DELETE FROM @tbl_identity2 

                  SET @splog= Concat(@splog, ', -done') 

				  end
				    UPDATE recharge 
                  SET    apiid = @ApiId, 
                         ourreftxnid = @OurRef ,
						 TxnId=(case when @TxnId>0 then @TxnId else TxnId end), 
						 Recharge_Commision=@usercommamt,
						 ApiComm=@apicommamt  
                  WHERE  Id = @SwitchedRecId 

                  SELECT @TxnId = txnid,  @RecId = @SwitchedRecId  FROM   recharge   with(nolock) WHERE  id = @SwitchedRecId 

						--end

                
                  IF( @Offline = 1 ) 
                    BEGIN 
                        SET @ErrorCode =100 
                        SET @ErrorDesc = 'Server Offline' 
                        SET @splog= Concat(@splog, ', DefualtOffline') 
                    END 
                  ELSE IF( @failed = 1 ) 
                    BEGIN 
                        SET @ErrorCode =101 
                        SET @ErrorDesc = 'Recharge Failed' 
                        SET @splog= Concat(@splog, ', defaultFailed') 
                    END 
                  ELSE IF( @pross = 1 ) 
                    BEGIN 
                        SET @ErrorCode =102 
                        SET @ErrorDesc = 'Recharge Processing' 

                        UPDATE recharge   SET    statusid = 2  WHERE  id = @SwitchedRecId 

						
                        SET @splog= Concat(@splog, ', DefaultProcessing') 
                    END 
                  ELSE 
                    BEGIN 
                        SET @ErrorCode =0 
                        SET @ErrorDesc ='Success.' 
                        SET @splog= Concat(@splog, ', success') 
                    END 
              END 
            ELSE 
              BEGIN 
                  SET @splog= Concat(@splog, ', validRequest') 

                  --begin transaction 
                  DECLARE @tbl_identity TABLE 
                    ( 
                       maxval BIGINT 
                    ) 

                  SET @splog= Concat(@splog, ', InsertREC') 

                  INSERT INTO Recharge 
                              (userid, 
                               apiid, 
                               customerno, 
                               opid, 
                               amount, 
                               rctypeid, 
                               statusid, 
                               requesttime, 
                               mediumid, 
                               ipaddress, 
                               usertxnid, 
                               ourreftxnid, 
                               circleid,
							   Recharge_Commision,
							   ApiComm,
							   WTYPEID  
                  ) 
                  output      inserted.id 
                  INTO @tbl_identity 
                  VALUES     (@UserId, 
                              @ApiId, 
                              @CustomerNo, 
                              @OpId, 
                              @Amount, 
                              1 --normal 
                              , 
                              5 --hold 
                              , 
                              Getdate(), 
                              2 --web 
                              , 
                              @IPAddress, 
                              @UserTxnId, 
                              @OurRef, 
                              (CASE  WHEN @CircleId > 0 THEN @CircleId  ELSE NULL   END), 
							  @usercommamt, 
							  @apicommamt  ,
							  @Wallettypeid
                  ) 

                  SET @splog= Concat(@splog, ', -done') 

                  SELECT @RecId = maxval 
                  FROM   @tbl_identity 

                  DELETE FROM @tbl_identity 

				 -- if(@Wallettypeid=2)
					--begin
     --             SET @splog= Concat(@splog, ', BillInsertTXN') 
     --             INSERT INTO BillTxnLedger 
     --                         (recid, 
     --                          userid, 
     --                          reftxnid, 
     --                          txndate, 
     --                          op_bal, 
     --                          cr_amt, 
     --                          db_amt, 
     --                          txntypeid, 
     --                          amttypeid, 
     --                          remark, 
     --                          addedbyid 
     --             --,LapuId 
     --             ) 
     --             output      inserted.id 
     --             INTO @tbl_identity 
     --             VALUES     ( @RecId, 
     --                          @UserId, 
     --                          @OurRef, 
     --                          Getdate(), 
     --                           Isnull((SELECT top(1) cl_bal  FROM   Billtxnledger with(nolock) WHERE userid = @UserId ORDER BY Id desc), 0  ), 
     --                          0, 
     --                          @DebitAmount, 
     --  1 --Recharge 
     --                          , 
     --                          2 --debit 
     --                          , 
     --                          'BillPayment', 
     --                          @UserId 
     --             --,(case when @LapuId>0 then @LapuId else NULL end) 
     --             ) 
					--end
				 -- else
					--begin
                  SET @splog= Concat(@splog, ', InsertTXN') 
                  INSERT INTO TxnLedger 
                              (recid, 
                               userid, 
                               reftxnid, 
                               txndate, 
                               op_bal, 
                               cr_amt, 
                               db_amt, 
                               txntypeid, 
                               amttypeid, 
                               remark, 
                               addedbyid 
                  --,LapuId 
                  ) 
                  output      inserted.id 
                  INTO @tbl_identity 
                  VALUES     ( @RecId, 
                               @UserId, 
                               @OurRef, 
                               Getdate(), 
                                Isnull((SELECT top(1) cl_bal  FROM   txnledger with(nolock) WHERE userid = @UserId ORDER BY Id desc), 0  ), 
                               0, 
                               @DebitAmount, 
                               1 --recharge 
                               , 
                               2 --debit 
                               , 
                               'recharge', 
                               @UserId 
                  --,(case when @LapuId>0 then @LapuId else NULL end) 
                  ) 
					--end

                  SET @splog= Concat(@splog, ', -done') 

                  SELECT @TxnId = maxval 
                  FROM   @tbl_identity 

                  DELETE FROM @tbl_identity 

                  --commit transaction 
				 -- if(@Wallettypeid=2)
					--begin
     --             SET @splog= Concat(@splog, ', UpdateBTxnId') 
     --             UPDATE recharge   SET    BTxnID = @TxnId   WHERE  id = @RecId 
					--end
				 -- else
					--begin
                  SET @splog= Concat(@splog, ', UpdateTxnId') 
                  UPDATE recharge   SET    txnid = @TxnId   WHERE  id = @RecId 
					--end
                  IF( @Offline = 1 ) 
                    BEGIN 
                        SET @ErrorCode =100 
                        SET @ErrorDesc = 'Server Offline' 
                        SET @splog= Concat(@splog, ', defaultOffline') 
                    END 
                  ELSE IF( @failed = 1 ) 
                    BEGIN 
                        SET @ErrorCode =101 
                        SET @ErrorDesc = 'Recharge Failed' 

                        UPDATE recharge  SET    responsetime = Getdate(),   statusmsg = @ErrorDesc  WHERE  id = @RecId 
						--if(@Wallettypeid=2)
      --                  INSERT INTO Billtxnledger 
      --                              (recid, 
      --                               userid, 
      --                               reftxnid, 
      --                               txndate, 
      --                               op_bal, 
      --                               cr_amt, 
      --                               db_amt, 
      --                               txntypeid, 
      --                               amttypeid, 
      --                               remark, 
      --                               addedbyid) 
      --                  output      inserted.id 
      --                  INTO @tbl_identity 
      --                  VALUES     ( @RecId, 
      --                               @UserId, 
      --                               @OurRef, 
      --                               Getdate(), 
      --                               Isnull((SELECT top(1) cl_bal  FROM   Billtxnledger  with(nolock) WHERE   userid =   @UserId order by Id desc), 0), 
      --                               @DebitAmount, 
      --                               0, 
      --                               1 --Recharge 
      --                               , 
      --                               1 --credit 
      --                               , 
      --                               'Refund Auto', 
      --                               @UserId ) 
						--else
                        INSERT INTO txnledger 
                                    (recid, 
                                     userid, 
                                     reftxnid, 
                                     txndate, 
                                     op_bal, 
                                     cr_amt, 
                                     db_amt, 
                                     txntypeid, 
                                     amttypeid, 
                                     remark, 
                                     addedbyid) 
                        output      inserted.id 
                        INTO @tbl_identity 
                        VALUES     ( @RecId, 
                                     @UserId, 
                                     @OurRef, 
                                     Getdate(), 
                                     Isnull((SELECT top(1) cl_bal  FROM   txnledger  with(nolock) WHERE   userid =   @UserId order by Id desc), 0), 
                                     @DebitAmount, 
                                     0, 
                                     1 --recharge 
                                     , 
                                     1 --credit 
                                     , 
                                     'Refund Auto', 
                                     @UserId ) 


                        SET @splog= Concat(@splog, ', defaultFailed') 
                    END 
                  ELSE IF( @pross = 1 ) 
                    BEGIN 
                        SET @ErrorCode =102 
                        SET @ErrorDesc = 'Recharge Processing' 

       UPDATE recharge  SET    statusid = 2,  responsetime = Getdate(),   statusmsg = @ErrorDesc   WHERE  id = @RecId 


                        SET @splog= Concat(@splog, ', defualtProcessing') 
                    END 
                  ELSE 
                    BEGIN 
                        SET @ErrorCode =0 
                        SET @ErrorDesc ='Success.' 
                        SET @splog= Concat(@splog, ', requestCreated') 
                    END 
              END 
           
	    END 

		IF(@IsRecCreate=1)
		begin

		  SET @splog= Concat(@splog, ', IsRecCreate=1, SwitchedRecId ='+convert(varchar(50),@SwitchedRecId)) 

		 DECLARE @tbl_identity1 TABLE 
                    ( 
                       maxval BIGINT 
                    ) 
					
			IF (not @SwitchedRecId > 0)
			BEGIN
			INSERT INTO Recharge 
                              (userid, 
                               apiid, 
                               customerno, 
                               opid, 
                               amount, 
                               rctypeid, 
                               statusid, 
                               requesttime, 
                               mediumid, 
                               ipaddress, 
                               usertxnid, 
                               ourreftxnid, 
                               circleid,
							   StatusMsg, 
							   Recharge_Commision, 
							   ApiComm  ,
							   WTYPEID
                  ) 
				  output      inserted.id 
                  INTO @tbl_identity1 
                  VALUES     (@UserId, 
                              @ApiId, 
                              @CustomerNo, 
                              @OpId, 
                              @Amount, 
                              1 --normal 
                              , 
                              5 --HOLD 
                              , 
                              Getdate(), 
                              2 --web 
                              , 
                              @IPAddress, 
                              @UserTxnId, 
                              @OurRef, 
                              (CASE  WHEN @CircleId > 0 THEN @CircleId  ELSE NULL   END), 
							  ('EZ00'+CONVERT(varchar(50),@ApiId)+'C'+CONVERT(varchar(50),@ErrorCode)), 
							  @usercommamt, 
							  @apicommamt,
							  @Wallettypeid  
                  ) 

			SELECT  @RecId=maxval from @tbl_identity1
			END
			ELSE
			BEGIN
			update Recharge set apiid=@ApiId,StatusMsg=StatusMsg+ ('|EZ00'+CONVERT(varchar(50),@ApiId)+'C'+CONVERT(varchar(50),@ErrorCode)), Recharge_Commision=@usercommamt, ApiComm=@apicommamt    where id=@SwitchedRecId
			set @RecId=@SwitchedRecId

			END
		
		if(@ErrorCode=32)
		set @ErrorCode=10
		
		end

      SET @splog= Concat(@splog, ', sp-end') 
      SET @Log=@splog 
	  --if(@Wallettypeid=2)
   --   SELECT @TxnId = Btxnid  FROM   recharge  with(nolock)  WHERE  id = @RecId 
	  --else
      SELECT @TxnId = txnid  FROM   recharge  with(nolock)  WHERE  id = @RecId 
  
  END
GO
